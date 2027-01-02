using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using CalmNews.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CalmNews.Tests.Integration;

public sealed class ApiTests(Postgres postgres) : IAsyncDisposable
{
    private readonly TestApp _app = new(postgres);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    private async Task<(HttpClient Client, string Key)> ReaderAsync()
    {
        await _app.ChangeAsync(db =>
        {
            if (!db.Invites.Any()) db.Invites.Add(new Invite { Token = "pozvanka", CreatedAt = _app.World.Now });
        });
        var client = _app.CreateClient();
        var response = await client.PostAsync("/api/invites/pozvanka/accept", null, Ct);
        response.EnsureSuccessStatusCode();
        return (client, (string)(await response.Content.ReadFromJsonAsync<JsonNode>(Ct))!["accessKey"]!);
    }

    private static Task<JsonNode?> GetAsync(HttpClient client, string url) => client.GetFromJsonAsync<JsonNode>(url, Ct);

    private static object Profile(double min = 5, string? email = null, int hour = 7, Dictionary<string, double>? categories = null, string[]? order = null) => new
    {
        name = "Já",
        digestEmail = email,
        digestHour = hour,
        thresholds = new { minSignificance = min, maxSensationalism = 7, maxNegativity = 10, categories = categories ?? [], categoryOrder = order ?? [] },
    };

    private async Task PublishAsync()
    {
        _app.World.Publish("ct24", "Povodně", 0, 8);
        _app.World.Publish("novinky", "Drobnost", 1.5, 3);
        await _app.Pipeline.CollectAsync(Ct);
    }

    private async Task<long> FirstEventIdAsync(HttpClient client) => (long)(await GetAsync(client, "/api/events"))![0]!["id"]!;

    private static async Task MarkAsync(HttpClient client, long id, string? verdict = null) =>
        (await client.PutAsJsonAsync($"/api/events/{id}/read", new { verdict }, Ct)).EnsureSuccessStatusCode();

    private static long[] Ids(JsonNode? list) => [.. list!.AsArray().Select(e => (long)e!["id"]!)];

    [Theory]
    [InlineData("/api/events")]
    [InlineData("/api/events/1")]
    [InlineData("/api/profile")]
    [InlineData("/api/admin/status")]
    public async Task Nothing_is_readable_without_access(string url) =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await _app.CreateClient().GetAsync(url, Ct)).StatusCode);

    [Fact]
    public async Task Two_readers_see_events_by_their_own_thresholds()
    {
        await PublishAsync();
        var (first, firstKey) = await ReaderAsync();
        var (second, secondKey) = await ReaderAsync();
        (await second.PutAsJsonAsync("/api/profile", Profile(min: 2), Ct)).EnsureSuccessStatusCode();

        Assert.NotEqual(firstKey, secondKey);
        Assert.Single((await GetAsync(first, "/api/events"))!.AsArray());
        Assert.Equal(2, (await GetAsync(second, "/api/events"))!.AsArray().Count);
        Assert.Equal(2, (await GetAsync(first, "/api/events?minSignificance=1"))!.AsArray().Count);
    }

    private async Task<HttpClient> ReaderOfEconomyAndSportAsync(object profile)
    {
        _app.World.PublishEconomyAndSport();
        await _app.Pipeline.CollectAsync(Ct);
        var (client, _) = await ReaderAsync();
        (await client.PutAsJsonAsync("/api/profile", profile, Ct)).EnsureSuccessStatusCode();
        return client;
    }

    private static async Task<(string, double)[]> ListAsync(HttpClient client, string url) =>
        [.. (await GetAsync(client, url))!.AsArray().Select(e => ((string)e!["category"]!, (double)e["significance"]!))];

    [Fact]
    public async Task Overview_is_grouped_by_category_in_the_readers_order()
    {
        var client = await ReaderOfEconomyAndSportAsync(Profile(order: ["sport", "economy"]));

        Assert.Equal([("sport", 5.5), ("economy", 9), ("economy", 8), ("economy", 7)], await ListAsync(client, "/api/events"));
        Assert.Equal([("sport", 5.5), ("economy", 9)], await ListAsync(client, "/api/events?limit=2"));
    }

    [Fact]
    public async Task Hidden_category_has_no_section()
    {
        var client = await ReaderOfEconomyAndSportAsync(Profile(categories: new() { ["sport"] = 0 }, order: ["sport", "economy"]));

        Assert.Equal([("economy", 9), ("economy", 8), ("economy", 7)], await ListAsync(client, "/api/events"));
    }

    [Theory]
    [InlineData("q=rozpo%C4%8Det", new[] { 9, 8, 7, 6, 5.5 })]
    [InlineData("category=economy", new[] { 9.0, 8, 7, 6 })]
    public async Task Search_and_category_filter_stay_one_list_by_significance(string filter, double[] expected)
    {
        var client = await ReaderOfEconomyAndSportAsync(Profile(order: ["sport", "economy"]));

        Assert.Equal(expected, (await ListAsync(client, $"/api/events?{filter}")).Select(e => e.Item2));
    }

    [Fact]
    public async Task Settings_without_an_order_are_saved_and_use_the_default_order()
    {
        var client = await ReaderOfEconomyAndSportAsync(new { name = "Já", digestHour = 7, thresholds = new { minSignificance = 5 } });

        Assert.Empty((await GetAsync(client, "/api/profile"))!["thresholds"]!["categoryOrder"]!.AsArray());
        Assert.Equal(["economy", "economy", "economy", "sport"], (await ListAsync(client, "/api/events")).Select(e => e.Item1));
    }

    private async Task<JsonNode> DetailOfFloodsAsync(Func<Task>? beforeReading = null)
    {
        var earlier = _app.World.Now.AddHours(-2);
        _app.World.Publish("ct24", "Povodně", 0, 8, at: earlier, keywords: [("Praha", "place"), ("DSA", "org")]);
        _app.World.Publish("novinky", "Velká voda", 0, 8, at: earlier.AddHours(1), keywords: [("dsa", "org"), ("povodeň", "topic")]);
        await _app.Pipeline.CollectAsync(Ct);
        if (beforeReading is not null) await beforeReading();
        var (client, _) = await ReaderAsync();
        var id = (long)Assert.Single((await GetAsync(client, "/api/events"))!.AsArray())!["id"]!;
        return (await GetAsync(client, $"/api/events/{id}"))!;
    }

    private static IEnumerable<(string, string)> Keywords(JsonNode detail) =>
        detail["keywords"]!.AsArray().Select(k => ((string)k!["text"]!, (string)k["kind"]!));

    [Fact]
    public async Task Detail_has_the_keywords_of_all_articles_in_their_original_spelling()
    {
        var detail = await DetailOfFloodsAsync();

        Assert.Equal([("DSA", "org"), ("Praha", "place"), ("povodeň", "topic")], Keywords(detail));
    }

    [Fact]
    public async Task Detail_without_the_score_of_one_article_has_the_keywords_of_the_others()
    {
        var detail = await DetailOfFloodsAsync(() => _app.ChangeAsync(db =>
            db.ArticleScores.Remove(db.ArticleScores.Single(s => db.Articles.Any(a => a.Id == s.ArticleId && a.Title == "Velká voda")))));

        Assert.Equal(2, detail["articles"]!.AsArray().Count);
        Assert.Equal([("Praha", "place"), ("DSA", "org")], Keywords(detail));
    }

    [Fact]
    public async Task Detail_shows_review_with_claims_and_original_articles()
    {
        await PublishAsync();
        await _app.Pipeline.ReviewAsync(Ct);
        var (client, _) = await ReaderAsync();
        var id = (long)(await GetAsync(client, "/api/events"))![0]!["id"]!;

        var detail = (await GetAsync(client, $"/api/events/{id}"))!;

        Assert.Equal("confirmed", (string?)detail["verdict"]);
        Assert.Equal("reported", (string?)detail["review"]!["claims"]![0]!["status"]);
        Assert.Equal("https://urad.test/tz", (string?)detail["review"]!["primarySourceUrl"]);
        Assert.Equal("Povodně", (string?)detail["articles"]![0]!["title"]);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/events/999999", Ct)).StatusCode);
    }

    [Theory]
    [InlineData("povod", 1)]
    [InlineData("rozpočet", 1)]
    [InlineData("100%", 0)]
    public async Task Search_covers_titles_and_keywords_and_treats_wildcards_as_text(string text, int expected)
    {
        await PublishAsync();
        var (client, _) = await ReaderAsync();

        Assert.Equal(expected, (await GetAsync(client, $"/api/events?q={Uri.EscapeDataString(text)}"))!.AsArray().Count);
    }

    [Fact]
    public async Task Invalid_settings_are_refused()
    {
        var (client, _) = await ReaderAsync();
        object[] invalid =
        [
            Profile(min: 11), Profile(email: "neni-email"), Profile(hour: 24), Profile(categories: new() { ["x"] = 1 }),
            Profile(order: ["x"]), Profile(order: ["sport", "sport"]),
        ];
        foreach (var bad in invalid)
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync("/api/profile", bad, Ct)).StatusCode);
        }
    }

    [Fact]
    public async Task Access_key_opens_the_same_profile_elsewhere()
    {
        var (client, key) = await ReaderAsync();
        (await client.PutAsJsonAsync("/api/profile", Profile(min: 9), Ct)).EnsureSuccessStatusCode();

        var phone = _app.CreateClient();
        (await phone.PostAsync($"/api/profile/open/{key}", null, Ct)).EnsureSuccessStatusCode();

        Assert.Equal(9, (double)(await GetAsync(phone, "/api/profile"))!["thresholds"]!["minSignificance"]!);
    }

    [Fact]
    public async Task Revoked_invitation_lets_nobody_in()
    {
        var admin = _app.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Admin-Key", TestApp.AdminKey);
        var invite = await (await admin.PostAsJsonAsync("/api/admin/invites", new { note = "test" }, Ct)).Content.ReadFromJsonAsync<JsonNode>(Ct);
        var token = (string)invite!["token"]!;
        Assert.Equal($"https://calm.test/pozvanka/{token}", (string?)invite["url"]);

        (await _app.CreateClient().PostAsync($"/api/invites/{token}/accept", null, Ct)).EnsureSuccessStatusCode();
        (await admin.DeleteAsync($"/api/admin/invites/{token}", Ct)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.NotFound, (await _app.CreateClient().PostAsync($"/api/invites/{token}/accept", null, Ct)).StatusCode);
    }

    [Fact]
    public async Task Invitation_admits_only_a_few_people()
    {
        await ReaderAsync();
        for (var i = 0; i < 4; i++) await ReaderAsync();

        var sixth = await _app.CreateClient().PostAsync("/api/invites/pozvanka/accept", null, Ct);

        Assert.Equal(HttpStatusCode.NotFound, sixth.StatusCode);
    }

    [Theory]
    [InlineData("cross-site", HttpStatusCode.Forbidden)]
    [InlineData("same-site", HttpStatusCode.Forbidden)]
    [InlineData("same-origin", HttpStatusCode.OK)]
    public async Task Another_site_cannot_switch_the_reader_to_a_different_profile(string site, HttpStatusCode expected)
    {
        var (_, key) = await ReaderAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/profile/open/{key}");
        request.Headers.Add("Sec-Fetch-Site", site);

        Assert.Equal(expected, (await _app.CreateClient().SendAsync(request, Ct)).StatusCode);
    }

    [Fact]
    public async Task Feed_has_the_events_of_the_digest()
    {
        await PublishAsync();
        var (_, key) = await ReaderAsync();
        _app.World.Now = _app.World.Now.AddHours(2);
        await _app.Pipeline.DigestAsync(Ct);

        var xml = await _app.CreateClient().GetStringAsync($"/feed.xml?profile={key}", Ct);

        Assert.Contains("Věcně: Povodně", xml);
        Assert.DoesNotContain("Drobnost", xml);
        Assert.Equal(HttpStatusCode.NotFound, (await _app.CreateClient().GetAsync($"/feed.xml?profile={Guid.NewGuid()}", Ct)).StatusCode);
    }

    [Fact]
    public async Task Digest_and_feed_ignore_read_marks()
    {
        await PublishAsync();
        var (client, key) = await ReaderAsync();
        await MarkAsync(client, await FirstEventIdAsync(client));
        _app.World.Now = _app.World.Now.AddHours(2);
        await _app.Pipeline.DigestAsync(Ct);

        var xml = await _app.CreateClient().GetStringAsync($"/feed.xml?profile={key}", Ct);

        Assert.Contains("Věcně: Povodně", xml);
    }

    [Fact]
    public async Task Status_reports_sources_and_spending()
    {
        await PublishAsync();
        var admin = _app.CreateClient();
        admin.DefaultRequestHeaders.Add("X-Admin-Key", TestApp.AdminKey);

        var status = (await GetAsync(admin, "/api/admin/status"))!;

        Assert.Equal(16, status["sources"]!.AsArray().Count);
        Assert.Contains(status["usageToday"]!.AsArray(), u => (string?)u!["stage"] == "triage" && (int)u["calls"]! == 2);
    }

    private static async Task<(HttpStatusCode Status, string Body)> McpAsync(HttpClient client, string method, object parameters)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = JsonContent.Create(new { jsonrpc = "2.0", id = 1, method, @params = parameters }),
        };
        request.Headers.Accept.ParseAdd("application/json, text/event-stream");
        using var response = await client.SendAsync(request, Ct);
        return (response.StatusCode, Encoding.UTF8.GetString(await response.Content.ReadAsByteArrayAsync(Ct)));
    }

    [Fact]
    public async Task Mcp_uses_the_profile_of_the_token()
    {
        await PublishAsync();
        var (_, key) = await ReaderAsync();
        var client = _app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await McpAsync(client, "tools/list", new { })).Status);

        client.DefaultRequestHeaders.Authorization = new("Bearer", key);
        var (status, tools) = await McpAsync(client, "tools/list", new { });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.All(["search_events", "get_event", "top_events"], name => Assert.Contains(name, tools));

        var (_, top) = await McpAsync(client, "tools/call", new { name = "top_events", arguments = new { } });
        Assert.Contains("Povodn", top);
        Assert.DoesNotContain("Drobnost", top);
    }

    private async Task PublishWithPhotosAsync()
    {
        var at = _app.World.Now;
        _app.World.Publish("irozhlas", "Povodně na Moravě", 0, 8, at: at.AddHours(-3), image: "https://i.test/tiny.jpg");
        _app.World.Publish("ct24", "Povodně", 0.05, 8, at: at.AddHours(-2));
        _app.World.Publish("novinky", "Velká voda", 0.1, 8, at: at.AddHours(-1), image: "https://i.test/large.jpg");
        await _app.Pipeline.CollectAsync(Ct);
    }

    [Fact]
    public async Task Event_has_the_same_photo_in_the_list_and_in_the_detail()
    {
        await PublishWithPhotosAsync();
        var (client, _) = await ReaderAsync();

        var listed = Assert.Single((await GetAsync(client, "/api/events"))!.AsArray())!;
        var detail = (await GetAsync(client, $"/api/events/{listed["id"]}"))!;

        Assert.Equal("https://i.test/large.jpg", (string?)listed["image"]!["url"]);
        Assert.Equal("Novinky.cz", (string?)listed["image"]!["source"]);
        Assert.StartsWith("https://www.novinky.cz/", (string?)listed["image"]!["articleUrl"]);
        Assert.True(JsonNode.DeepEquals(listed["image"], detail["image"]));
    }

    [Fact]
    public async Task Mcp_returns_the_photo_of_an_event()
    {
        await PublishWithPhotosAsync();
        var (_, key) = await ReaderAsync();
        var client = _app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", key);

        var (_, top) = await McpAsync(client, "tools/call", new { name = "top_events", arguments = new { } });

        Assert.Contains("https://i.test/large.jpg", top);
        Assert.DoesNotContain("https://i.test/tiny.jpg", top);
    }

    [Fact]
    public async Task Mcp_leaves_the_read_mark_out_of_an_event()
    {
        await PublishAsync();
        var (reader, key) = await ReaderAsync();
        var id = await FirstEventIdAsync(reader);
        await MarkAsync(reader, id);
        var client = _app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", key);

        var (_, answer) = await McpAsync(client, "tools/call", new { name = "get_event", arguments = new { id } });

        Assert.Contains("Povodn", answer);
        Assert.DoesNotContain("isRead", answer);
    }

    [Fact]
    public async Task Event_without_a_photo_says_so()
    {
        await PublishAsync();
        var (client, _) = await ReaderAsync();

        var listed = (await GetAsync(client, "/api/events"))![0]!.AsObject();
        Assert.True(listed.ContainsKey("image"));
        Assert.Null(listed["image"]);
    }

    [Fact]
    public async Task Pages_may_show_pictures_from_https_only()
    {
        using var response = await _app.CreateClient().GetAsync("/health", Ct);

        Assert.Contains("img-src 'self' data: https:;", Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        Assert.Equal("no-referrer", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
    }

    [Fact]
    public async Task Health_answers_and_unknown_api_path_is_not_the_web_page()
    {
        Assert.Equal("Healthy", await _app.CreateClient().GetStringAsync("/health", Ct));
        Assert.Equal(HttpStatusCode.NotFound, (await _app.CreateClient().GetAsync("/api/nic", Ct)).StatusCode);
    }

    [Fact]
    public async Task Marking_an_event_read_saves_the_label_the_reader_saw()
    {
        await PublishAsync();
        var (client, _) = await ReaderAsync();
        var id = await FirstEventIdAsync(client);

        var first = await client.PutAsJsonAsync($"/api/events/{id}/read", new { verdict = "developing" }, Ct);
        var second = await client.PutAsJsonAsync($"/api/events/{id}/read", new { verdict = (string?)null }, Ct);

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
        var mark = Assert.Single(await _app.QueryAsync(db => db.EventReads.ToListAsync()));
        Assert.Equal(id, mark.ClusterId);
        Assert.Null(mark.Verdict);
        Assert.Equal(_app.World.Now, mark.ReadAt);
    }

    [Fact]
    public async Task Marking_twice_at_once_keeps_one_mark()
    {
        await PublishAsync();
        var (client, _) = await ReaderAsync();
        var id = await FirstEventIdAsync(client);

        var answers = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            client.PutAsJsonAsync($"/api/events/{id}/read", new { verdict = "confirmed" }, Ct)));

        Assert.All(answers, a => Assert.Equal(HttpStatusCode.NoContent, a.StatusCode));
        Assert.Equal(1, await _app.QueryAsync(db => db.EventReads.CountAsync()));
    }

    [Fact]
    public async Task Unknown_label_or_event_is_refused()
    {
        await PublishAsync();
        var (client, _) = await ReaderAsync();
        var id = await FirstEventIdAsync(client);

        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync("/api/events/999999/read", new { verdict = "confirmed" }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/events/{id}/read", new { verdict = "nonsense" }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutAsJsonAsync($"/api/events/{id}/read", new { verdict = 99 }, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _app.CreateClient().PutAsJsonAsync($"/api/events/{id}/read", new { verdict = "confirmed" }, Ct)).StatusCode);
        Assert.Equal(0, await _app.QueryAsync(db => db.EventReads.CountAsync()));
    }

    [Fact]
    public async Task Unmarking_removes_the_mark_and_may_be_repeated()
    {
        await PublishAsync();
        var (client, _) = await ReaderAsync();
        var id = await FirstEventIdAsync(client);
        (await client.PutAsJsonAsync($"/api/events/{id}/read", new { verdict = (string?)null }, Ct)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/events/{id}/read", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/events/{id}/read", Ct)).StatusCode);
        Assert.Equal(0, await _app.QueryAsync(db => db.EventReads.CountAsync()));
    }

    [Fact]
    public async Task Marks_go_away_with_the_profile()
    {
        await PublishAsync();
        var (client, _) = await ReaderAsync();
        var id = await FirstEventIdAsync(client);
        (await client.PutAsJsonAsync($"/api/events/{id}/read", new { verdict = (string?)null }, Ct)).EnsureSuccessStatusCode();

        (await client.DeleteAsync("/api/profile", Ct)).EnsureSuccessStatusCode();

        Assert.Equal(0, await _app.QueryAsync(db => db.EventReads.CountAsync()));
    }

    [Fact]
    public async Task Read_event_is_hidden_for_its_reader_until_asked_for()
    {
        await PublishAsync();
        var (reader, _) = await ReaderAsync();
        var (other, _) = await ReaderAsync();
        var id = await FirstEventIdAsync(reader);

        await MarkAsync(reader, id);

        Assert.Empty((await GetAsync(reader, "/api/events"))!.AsArray());
        var all = (await GetAsync(reader, "/api/events?includeRead=true&minSignificance=1"))!.AsArray();
        Assert.Equal(2, all.Count);
        Assert.All(all, e => Assert.Equal((long)e!["id"]! == id, (bool)e["isRead"]!));
        Assert.Equal([id], Ids(await GetAsync(other, "/api/events")));
        Assert.False((bool)(await GetAsync(other, "/api/events"))![0]!["isRead"]!);
    }

    [Fact]
    public async Task Read_event_makes_room_for_the_next_one()
    {
        await PublishAsync();
        var (client, _) = await ReaderAsync();
        var top = await FirstEventIdAsync(client);

        await MarkAsync(client, top);

        var next = Assert.Single(Ids(await GetAsync(client, "/api/events?limit=1&minSignificance=1")));
        Assert.NotEqual(top, next);
    }

    [Fact]
    public async Task Read_event_makes_room_for_the_fourth_one_in_its_section()
    {
        var client = await ReaderOfEconomyAndSportAsync(Profile(order: ["sport", "economy"]));
        var economy = Ids(await GetAsync(client, "/api/events"))[1];

        await MarkAsync(client, economy);

        Assert.Equal([("sport", 5.5), ("economy", 8), ("economy", 7), ("economy", 6)], await ListAsync(client, "/api/events"));
    }

    [Fact]
    public async Task Sections_with_read_events_keep_their_order()
    {
        var client = await ReaderOfEconomyAndSportAsync(Profile(order: ["sport", "economy"]));
        var before = Ids(await GetAsync(client, "/api/events"));
        await MarkAsync(client, before[1]);

        var all = (await GetAsync(client, "/api/events?includeRead=true"))!;

        Assert.Equal(before, Ids(all));
        Assert.Equal([false, true, false, false], all.AsArray().Select(e => (bool)e!["isRead"]!));
    }

    [Fact]
    public async Task Read_event_comes_back_when_its_label_changes()
    {
        await PublishAsync();
        var (client, _) = await ReaderAsync();
        var id = await FirstEventIdAsync(client);
        await MarkAsync(client, id);

        await _app.Pipeline.ReviewAsync(Ct);   // the event becomes "confirmed"

        var listed = Assert.Single((await GetAsync(client, "/api/events"))!.AsArray());
        Assert.False((bool)listed!["isRead"]!);

        await MarkAsync(client, id, "developing");   // a label the reader saw before it changed
        Assert.Single((await GetAsync(client, "/api/events"))!.AsArray());

        await MarkAsync(client, id, "confirmed");
        Assert.Empty((await GetAsync(client, "/api/events"))!.AsArray());
    }

    [Fact]
    public async Task Detail_says_whether_this_reader_has_read_the_event_with_its_current_label()
    {
        await PublishAsync();
        var (reader, _) = await ReaderAsync();
        var (other, _) = await ReaderAsync();
        var id = await FirstEventIdAsync(reader);
        async Task<bool> IsReadAsync(HttpClient client) => (bool)(await GetAsync(client, $"/api/events/{id}"))!["isRead"]!;
        Assert.False(await IsReadAsync(reader));

        await MarkAsync(reader, id);

        Assert.True(await IsReadAsync(reader));
        Assert.False(await IsReadAsync(other));

        await _app.Pipeline.ReviewAsync(Ct);   // the event becomes "confirmed"
        Assert.False(await IsReadAsync(reader));
    }

    [Fact]
    public async Task Search_finds_read_events_too()
    {
        await PublishAsync();
        var (client, _) = await ReaderAsync();
        var id = await FirstEventIdAsync(client);
        await MarkAsync(client, id);

        var found = Assert.Single((await GetAsync(client, "/api/events?q=povod"))!.AsArray());

        Assert.True((bool)found!["isRead"]!);
    }
}
