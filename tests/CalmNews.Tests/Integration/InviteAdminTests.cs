using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Azure;
using CalmNews.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using static CalmNews.Tests.Integration.ApiCalls;

namespace CalmNews.Tests.Integration;

public sealed class InviteAdminTests(Postgres postgres) : IAsyncDisposable
{
    private const string InvitesUrl = "/api/admin/invites";
    private const string Address = "petr@example.cz";

    private readonly TestApp _app = new(postgres);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    private Task<HttpResponseMessage> PostAsync(string? note = null, string? email = null) =>
        KeyAdmin(_app).PostAsJsonAsync(InvitesUrl, new { note, email }, Ct);

    private static async Task<JsonNode> BodyAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonNode>(Ct))!;
    }

    private async Task<JsonNode> CreateAsync(string? note = null, string? email = null) => await BodyAsync(await PostAsync(note, email));

    private async Task<JsonArray> ListAsync() => (await GetAsync(KeyAdmin(_app), InvitesUrl))!.AsArray();

    private async Task<JsonNode> ListedAsync(string token) => (await ListAsync()).Single(i => (string)i!["token"]! == token)!;

    private Task<HttpResponseMessage> SendAsync(string token) => KeyAdmin(_app).PostAsync($"{InvitesUrl}/{token}/send", null, Ct);

    private Task<HttpResponseMessage> RevokeAsync(string token) => KeyAdmin(_app).DeleteAsync($"{InvitesUrl}/{token}", Ct);

    private async Task<HttpClient> AcceptAsync(string token, HttpClient? client = null)
    {
        client ??= _app.CreateClient();
        (await client.PostAsync($"/api/invites/{token}/accept", null, Ct)).EnsureSuccessStatusCode();
        return client;
    }

    private static string Token(JsonNode invite) => (string)invite["token"]!;

    private static DateTimeOffset? Time(JsonNode invite, string name) => (DateTimeOffset?)invite[name];

    [Fact]
    public async Task Invitation_without_an_address_sends_nothing()
    {
        var invite = await CreateAsync("Petr");

        Assert.Empty(_app.World.Emails);
        Assert.False(invite.AsObject().ContainsKey("isSent"));
        Assert.Null(invite["email"]);
        Assert.Null(invite["sentAt"]);
    }

    [Fact]
    public async Task Invitation_with_an_address_is_sent_there_with_its_link()
    {
        var invite = await CreateAsync("Petr", Address);

        var (to, content) = Assert.Single(_app.World.Emails);
        Assert.Equal(Address, to);
        Assert.Contains((string)invite["url"]!, content.Text);
        Assert.True((bool)invite["isSent"]!);
        Assert.Equal(_app.World.Now, Time(invite, "sentAt"));
        Assert.Equal(_app.World.Now, Time(await ListedAsync(Token(invite)), "sentAt"));
    }

    [Theory]
    [InlineData(" petr@example.cz ", Address)]
    [InlineData("   ", null)]
    public async Task Address_is_trimmed_and_empty_means_none(string given, string? stored)
    {
        var invite = await CreateAsync(email: given);

        Assert.Equal(stored, (string?)(await ListedAsync(Token(invite)))["email"]);
    }

    public static TheoryData<string> InvalidAddresses => new()
    {
        "Petr <petr@example.cz>",
        "petr",
        new string('a', 255 - "@example.cz".Length) + "@example.cz",
    };

    [Theory]
    [MemberData(nameof(InvalidAddresses))]
    public async Task Invalid_address_is_refused_and_nothing_is_saved(string email)
    {
        var response = await PostAsync(email: email);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("E-mail nemá správný tvar.", await response.Content.ReadFromJsonAsync<string>(Ct));
        Assert.Empty(await ListAsync());
        Assert.Empty(_app.World.Emails);
    }

    [Fact]
    public async Task Note_is_trimmed_and_limited()
    {
        Assert.Equal("", (string)(await CreateAsync("   "))["note"]!);
        Assert.Equal("Petr", (string)(await CreateAsync(" Petr "))["note"]!);
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(new string('a', 100))).StatusCode);

        var tooLong = await PostAsync(new string('a', 101));

        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Equal("Poznámka může mít nejvýš 100 znaků.", await tooLong.Content.ReadFromJsonAsync<string>(Ct));
        Assert.Equal(3, (await ListAsync()).Count);
    }

    [Fact]
    public async Task Failed_sending_keeps_the_invitation_and_logs_no_address()
    {
        _app.World.IsEmailDown = true;

        var invite = await CreateAsync("Petr", Address);

        Assert.False((bool)invite["isSent"]!);
        Assert.Null(invite["sentAt"]);
        Assert.Equal(Address, (string?)(await ListedAsync(Token(invite)))["email"]);
        var warning = Assert.Single(_app.Logs, l => l.Level == LogLevel.Warning && l.Message.Contains("e-mail is down"));
        Assert.Contains(nameof(InvalidOperationException), warning.Message);
        Assert.Contains("[address]", warning.Message);
        Assert.DoesNotContain(Token(invite), warning.Message);
        Assert.False(warning.HasException);
        Assert.DoesNotContain(_app.Logs, l => l.Message.Contains(Address, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Failure_of_the_e_mail_service_is_logged_by_status_and_code_only()
    {
        var encoded = Uri.EscapeDataString(Address);
        _app.World.EmailFailure = new RequestFailedException(429, $"{{\"recipient\":\"{encoded}\"}}", "TooManyRequests", null);

        var invite = await CreateAsync("Petr", Address);

        Assert.False((bool)invite["isSent"]!);
        var warning = Assert.Single(_app.Logs, l => l.Level == LogLevel.Warning && l.Message.StartsWith("Invitation e-mail", StringComparison.Ordinal));
        Assert.Contains(nameof(RequestFailedException), warning.Message);
        Assert.Contains("429", warning.Message);
        Assert.Contains("TooManyRequests", warning.Message);
        Assert.False(warning.HasException);
        Assert.DoesNotContain(_app.Logs, l => l.Message.Contains(Address, StringComparison.OrdinalIgnoreCase)
            || l.Message.Contains(encoded, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Sending_which_takes_too_long_counts_as_failed()
    {
        await using var app = new TestApp(postgres, new Dictionary<string, string> { ["Email:InviteSendTimeoutSeconds"] = "1" });
        app.World.IsEmailStuck = true;
        var admin = KeyAdmin(app);
        // Far above the setting and below the default, so that only the setting can make the test pass.
        var patience = TimeSpan.FromSeconds(8);

        var created = await BodyAsync(await admin.PostAsJsonAsync(InvitesUrl, new { email = Address }, Ct).WaitAsync(patience, Ct));
        var again = await BodyAsync(await admin.PostAsync($"{InvitesUrl}/{Token(created)}/send", null, Ct).WaitAsync(patience, Ct));

        Assert.False((bool)created["isSent"]!);
        Assert.False((bool)again["isSent"]!);
        var listed = Assert.Single((await GetAsync(admin, InvitesUrl))!.AsArray())!;
        Assert.Null(listed["sentAt"]);
        Assert.Equal(2, app.Logs.Count(l => l.Level == LogLevel.Warning && l.Message.StartsWith("Invitation e-mail", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Sending_again_moves_the_time_and_a_failure_keeps_it()
    {
        var token = Token(await CreateAsync(email: Address));
        var first = _app.World.Now;

        _app.World.Now = first.AddHours(1);
        var again = await BodyAsync(await SendAsync(token));

        Assert.True((bool)again["isSent"]!);
        Assert.Equal(first.AddHours(1), Time(again, "sentAt"));
        Assert.Equal([Address, Address], _app.World.Emails.Select(e => e.To));

        _app.World.Now = first.AddHours(2);
        _app.World.IsEmailDown = true;
        var failed = await BodyAsync(await SendAsync(token));

        Assert.False((bool)failed["isSent"]!);
        Assert.Equal(first.AddHours(1), Time(failed, "sentAt"));
        Assert.Equal(first.AddHours(1), Time(await ListedAsync(token), "sentAt"));
    }

    [Fact]
    public async Task Sending_again_is_refused_when_there_is_nobody_to_send_to_or_nothing_left()
    {
        var withoutAddress = Token(await CreateAsync());
        var revoked = Token(await CreateAsync(email: Address));
        (await RevokeAsync(revoked)).EnsureSuccessStatusCode();
        var usedUp = Token(await CreateAsync(email: Address));
        await _app.QueryAsync(db => db.Invites.Where(i => i.Token == usedUp)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.Uses, Invite.MaxUses), Ct));
        var sent = _app.World.Emails.Count;

        foreach (var token in new[] { withoutAddress, revoked, usedUp })
            Assert.Equal(HttpStatusCode.Conflict, (await SendAsync(token)).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync("unknown")).StatusCode);
        Assert.Equal(sent, _app.World.Emails.Count);
    }

    [Fact]
    public async Task Address_is_erased_when_the_invitation_is_accepted_or_revoked()
    {
        var accepted = Token(await CreateAsync(email: Address));
        var revoked = Token(await CreateAsync(email: Address));

        await AcceptAsync(accepted);
        (await RevokeAsync(revoked)).EnsureSuccessStatusCode();

        Assert.Null((await ListedAsync(accepted))["email"]);
        Assert.Null((await ListedAsync(revoked))["email"]);
    }

    [Fact]
    public async Task Invitations_are_listed_newest_first_with_their_uses()
    {
        var older = await CreateAsync("Rodiče");
        _app.World.Now = _app.World.Now.AddMinutes(1);
        var newer = await CreateAsync("Jana");
        await AcceptAsync(Token(older));
        await AcceptAsync(Token(older));
        (await RevokeAsync(Token(newer))).EnsureSuccessStatusCode();

        var list = await ListAsync();

        Assert.Equal([Token(newer), Token(older)], list.Select(i => Token(i!)));
        var listed = list[1]!;
        Assert.Equal("Rodiče", (string)listed["note"]!);
        Assert.Equal(2, (int)listed["uses"]!);
        Assert.Equal(Invite.MaxUses, (int)listed["maxUses"]!);
        Assert.Equal($"https://calm.test/pozvanka/{Token(older)}", (string)listed["url"]!);
        Assert.Equal(_app.World.Now.AddMinutes(-1), Time(listed, "createdAt"));
        Assert.Null(listed["revokedAt"]);
        Assert.Equal(_app.World.Now, Time(list[0]!, "revokedAt"));
        Assert.False(listed.AsObject().ContainsKey("isSent"));
    }

    [Fact]
    public async Task Accepting_records_where_the_reader_came_from()
    {
        var token = Token(await CreateAsync("Petr"));

        var reader = await AcceptAsync(token);
        await AcceptAsync(token, reader);

        var profile = Assert.Single(await _app.QueryAsync(db => db.Profiles.AsNoTracking().ToListAsync(Ct)));
        Assert.Equal(token, profile.InviteToken);
        Assert.Equal(1, (int)(await ListedAsync(token))["uses"]!);
    }

    [Fact]
    public async Task Old_script_still_gets_token_and_url()
    {
        var invite = await BodyAsync(await KeyAdmin(_app).PostAsJsonAsync(InvitesUrl, new { note = "x" }, Ct));

        Assert.NotEmpty(Token(invite));
        Assert.Equal($"https://calm.test/pozvanka/{Token(invite)}", (string)invite["url"]!);
    }
}
