using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using CalmNews.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using static CalmNews.Tests.Integration.ApiCalls;

namespace CalmNews.Tests.Integration;

public sealed class ReaderAdminTests(Postgres postgres) : IAsyncDisposable
{
    private const string ProfilesUrl = "/api/admin/profiles";
    private const string InvitesUrl = "/api/admin/invites";
    private const string Invitation = "pozvanka";
    private const string Address = "petr@example.cz";

    private readonly TestApp _app = new(postgres);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    private Task InviteAsync(string note = "Petr", string? email = null) => _app.ChangeAsync(db =>
        db.Invites.Add(new Invite { Token = Invitation, Note = note, Email = email, CreatedAt = _app.World.Now }));

    private Task<Guid> AdminIdAsync(string key) =>
        _app.QueryAsync(db => db.Profiles.Where(p => p.Id == Guid.Parse(key)).Select(p => p.AdminId).SingleAsync(Ct));

    private Task<HttpResponseMessage> RemoveAsync(object adminId, string query = "") =>
        KeyAdmin(_app).DeleteAsync($"{ProfilesUrl}/{adminId}{query}", Ct);

    private Task<Invite> InvitationAsync() => _app.QueryAsync(db => db.Invites.AsNoTracking().SingleAsync(Ct));

    private async Task<HttpStatusCode> AcceptAsync() =>
        (await _app.CreateClient().PostAsync($"/api/invites/{Invitation}/accept", null, Ct)).StatusCode;

    [Fact]
    public async Task Readers_are_listed_with_their_origin_and_without_their_keys()
    {
        await InviteAsync("Petr");
        var (reader, readerKey) = await ReaderAsync(_app);
        var update = new { name = "Petr K.", digestEmail = Address, digestHour = 7, thresholds = new { minSignificance = 5 } };
        (await reader.PutAsJsonAsync("/api/profile", update, Ct)).EnsureSuccessStatusCode();
        _app.World.Now = _app.World.Now.AddMinutes(1);
        var unknown = new Profile { Id = Guid.NewGuid(), Name = "Beze jména", CreatedAt = _app.World.Now };
        await _app.ChangeAsync(db => db.Profiles.Add(unknown));
        _app.World.Now = _app.World.Now.AddMinutes(1);
        var (_, adminKey) = await CookieAdminAsync(_app);

        var text = await KeyAdmin(_app).GetStringAsync(ProfilesUrl, Ct);

        var list = JsonNode.Parse(text)!.AsArray();
        Assert.Equal(
            [await AdminIdAsync(adminKey), await AdminIdAsync(unknown.Id.ToString()), await AdminIdAsync(readerKey)],
            list.Select(p => (Guid)p!["adminId"]!));
        Assert.Equal([true, false, false], list.Select(p => (bool)p!["isAdmin"]!));
        Assert.Equal(["", "Beze jména", "Petr K."], list.Select(p => (string)p!["name"]!));
        Assert.Equal([Invitation, null, Invitation], list.Select(p => (string?)p!["inviteToken"]));
        Assert.Equal(["Petr", null, "Petr"], list.Select(p => (string?)p!["inviteNote"]));
        Assert.Equal(_app.World.Now, (DateTimeOffset)list[0]!["createdAt"]!);
        foreach (var secret in new[] { readerKey, adminKey, unknown.Id.ToString(), Address, "digestEmail" })
            Assert.DoesNotContain(secret, text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task No_admin_answer_contains_an_access_key()
    {
        await ReaderAsync(_app);
        await CookieAdminAsync(_app);
        var admin = KeyAdmin(_app);
        var created = await admin.PostAsJsonAsync(InvitesUrl, new { note = "Jana", email = Address }, Ct);
        var token = (string)(await created.Content.ReadFromJsonAsync<JsonNode>(Ct))!["token"]!;
        var sent = await admin.PostAsync($"{InvitesUrl}/{token}/send", null, Ct);
        sent.EnsureSuccessStatusCode();

        List<string> answers = [await created.Content.ReadAsStringAsync(Ct), await sent.Content.ReadAsStringAsync(Ct)];
        foreach (var (method, url) in AdminAccessTests.Routes.Select(row => row.Data))
        {
            if (method == "GET") answers.Add(await admin.GetStringAsync(url, Ct));
        }

        var keys = await _app.QueryAsync(db => db.Profiles.Select(p => p.Id).ToListAsync(Ct));
        Assert.Equal(2, keys.Count);
        Assert.All(answers, answer => Assert.All(keys, key => Assert.DoesNotContain(key.ToString(), answer, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public async Task Removing_a_reader_takes_the_profile_and_what_belongs_to_it()
    {
        await InviteAsync(email: Address);
        var (reader, key) = await ReaderAsync(_app);
        var id = Guid.Parse(key);
        var now = _app.World.Now;
        var cluster = new Cluster { FirstSeenAt = now, LastArticleAt = now, UpdatedAt = now };
        await _app.ChangeAsync(db => db.Clusters.Add(cluster));
        await _app.ChangeAsync(db =>
        {
            db.EventReads.Add(new EventRead { ProfileId = id, ClusterId = cluster.Id, ReadAt = now });
            db.TopicPreferences.Add(new TopicPreference { ProfileId = id, Keyword = "inflace", Level = 1, UpdatedAt = now });
            db.Digests.Add(new Digest { ProfileId = id, Date = DateOnly.FromDateTime(now.UtcDateTime), CreatedAt = now });
        });

        var response = await RemoveAsync(await AdminIdAsync(key));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await reader.GetAsync("/api/profile", Ct)).StatusCode);
        Assert.Equal(0, await _app.QueryAsync(db => db.EventReads.CountAsync(Ct)));
        Assert.Equal(0, await _app.QueryAsync(db => db.TopicPreferences.CountAsync(Ct)));
        Assert.Equal(0, await _app.QueryAsync(db => db.Digests.CountAsync(Ct)));
        Assert.Null((await InvitationAsync()).RevokedAt);
        Assert.Equal(HttpStatusCode.OK, await AcceptAsync());
    }

    [Fact]
    public async Task Removing_with_the_invitation_revokes_it_and_erases_its_address()
    {
        await InviteAsync();
        var (_, removedKey) = await ReaderAsync(_app);
        var (other, _) = await ReaderAsync(_app);
        // Accepting erases the address, so it is put back to see that removing erases it too.
        await _app.QueryAsync(db => db.Invites.ExecuteUpdateAsync(s => s.SetProperty(i => i.Email, Address), Ct));

        var response = await RemoveAsync(await AdminIdAsync(removedKey), "?revokeInvite=true");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var invite = await InvitationAsync();
        Assert.Equal(_app.World.Now, invite.RevokedAt);
        Assert.Null(invite.Email);
        Assert.Equal(HttpStatusCode.NotFound, await AcceptAsync());
        Assert.Equal(HttpStatusCode.OK, (await other.GetAsync("/api/profile", Ct)).StatusCode);
    }

    [Fact]
    public async Task Revoked_invitation_keeps_the_time_it_was_revoked()
    {
        await InviteAsync();
        var (_, key) = await ReaderAsync(_app);
        var revokedAt = _app.World.Now;
        (await KeyAdmin(_app).DeleteAsync($"{InvitesUrl}/{Invitation}", Ct)).EnsureSuccessStatusCode();
        _app.World.Now = revokedAt.AddHours(1);

        var response = await RemoveAsync(await AdminIdAsync(key), "?revokeInvite=true");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(revokedAt, (await InvitationAsync()).RevokedAt);
    }

    [Fact]
    public async Task Admin_cannot_be_removed()
    {
        var (admin, key) = await CookieAdminAsync(_app);

        var response = await RemoveAsync(await AdminIdAsync(key), "?revokeInvite=true");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/profile", Ct)).StatusCode);
        Assert.Null((await InvitationAsync()).RevokedAt);
    }

    [Theory]
    [InlineData("0b9f0f2e-5d7a-4a4e-9c55-0d6a1f0c2b11")]
    [InlineData("abc")]
    public async Task Unknown_or_malformed_reader_is_not_found(string adminId)
    {
        await ReaderAsync(_app);

        Assert.Equal(HttpStatusCode.NotFound, (await RemoveAsync(adminId)).StatusCode);
        Assert.Equal(1, await _app.QueryAsync(db => db.Profiles.CountAsync(Ct)));
    }

    [Fact]
    public async Task Reader_removed_twice_is_not_found_the_second_time()
    {
        var (_, key) = await ReaderAsync(_app);
        var adminId = await AdminIdAsync(key);

        Assert.Equal(HttpStatusCode.NoContent, (await RemoveAsync(adminId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await RemoveAsync(adminId)).StatusCode);
    }
}
