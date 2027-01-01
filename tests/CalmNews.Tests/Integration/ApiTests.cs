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

    private static async Task<long> FirstEventIdAsync(HttpClient client) => (long)(await GetAsync(client, "/api/events"))![0]!["id"]!;

    private static async Task MarkAsync(HttpClient client, long id, string? verdict = null) =>
        (await client.PutAsJsonAsync($"/api/events/{id}/read", new { verdict }, Ct)).EnsureSuccessStatusCode();

    private static long[] Ids(JsonNode? list) => [.. list!.AsArray().Select(e => (long)e!["id"]!)];

    private static Task<HttpResponseMessage> PreferAsync(HttpClient client, long id, string direction) =>
        client.PostAsJsonAsync($"/api/events/{id}/preference", new { direction }, Ct);

    /// <summary>Sends the action and returns the topics of the answer.</summary>
    private static async Task<(string Keyword, int Level)[]> MovedAsync(HttpClient client, long id, string direction)
    {
        var response = await PreferAsync(client, id, direction);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return Topics(await response.Content.ReadFromJsonAsync<JsonNode>(Ct));
    }

    private static (string Keyword, int Level)[] Topics(JsonNode? answer) =>
        [.. answer!.AsArray().Select(t => ((string)t!["keyword"]!, (int)t["level"]!))];

    private static async Task<(string Keyword, int Level)[]> LearnedAsync(HttpClient client) =>
        Topics(await GetAsync(client, "/api/profile/topics"));

    private static async Task<long> EventAsync(HttpClient client, string title) => (long)(await GetAsync(client, "/api/events"))!.AsArray()
        .Single(e => (string?)e!["title"] == $"Věcně: {title}")!["id"]!;

    /// <summary>Titles of the listed events as they were published, in the order of the list.</summary>
    private static async Task<string[]> TitlesAsync(HttpClient client, string url = "/api/events") =>
        [.. (await GetAsync(client, url))!.AsArray().Select(e => ((string)e!["title"]!).Replace("Věcně: ", ""))];

    private Task<List<TopicPreference>> StoredAsync() => _app.QueryAsync(db => db.TopicPreferences.AsNoTracking().ToListAsync(Ct));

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
        _app.World.Publish("irozhlas", "Přestup", 3, 5.5, category: "sport", keywords: [("hokej", "topic")]);
        await PublishAsync();
        var (reader, key) = await ReaderAsync();
        var client = _app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await McpAsync(client, "tools/list", new { })).Status);

        client.DefaultRequestHeaders.Authorization = new("Bearer", key);
        var (status, tools) = await McpAsync(client, "tools/list", new { });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.All(["search_events", "get_event", "top_events"], name => Assert.Contains(name, tools));

        var (_, top) = await McpAsync(client, "tools/call", new { name = "top_events", arguments = new { } });
        Assert.Contains("Povodn", top);
        Assert.DoesNotContain("Drobnost", top);

        // Non-ASCII letters are escaped in the answer, so "estup" stands for "Přestup".
        object[] lists = [new { name = "top_events", arguments = new { } }, new { name = "search_events", arguments = new { text = "Přestup" } }];
        foreach (var list in lists) Assert.Contains("estup", (await McpAsync(client, "tools/call", list)).Body);
        var transfer = await EventAsync(reader, "Přestup");
        for (var i = 0; i < 2; i++) await MovedAsync(reader, transfer, "less");
        foreach (var list in lists)
        {
            var (code, body) = await McpAsync(client, "tools/call", list);
            Assert.Equal(HttpStatusCode.OK, code);
            Assert.DoesNotContain("isError\":true", body);
            Assert.DoesNotContain("estup", body);
        }
    }

    [Fact]
    public async Task More_and_less_move_the_levels_of_the_events_topics()
    {
        await PublishAsync();
        var (client, key) = await ReaderAsync();
        var id = await FirstEventIdAsync(client);

        await MovedAsync(client, id, "less");
        _app.World.Now = _app.World.Now.AddMinutes(1);
        Assert.Equal([("rozpočet", -2)], await MovedAsync(client, id, "less"));

        var row = Assert.Single(await StoredAsync());
        Assert.Equal((Guid.Parse(key), "rozpočet", -2, _app.World.Now), (row.ProfileId, row.Keyword, row.Level, row.UpdatedAt));

        await MovedAsync(client, id, "more");
        Assert.Equal([("rozpočet", 0)], await MovedAsync(client, id, "more"));
        Assert.Empty(await StoredAsync());
    }

    [Theory]
    [InlineData("less", -6)]
    [InlineData("more", 6)]
    public async Task Levels_stop_at_the_limits(string direction, int limit)
    {
        await PublishAsync();
        var (client, _) = await ReaderAsync();
        var id = await FirstEventIdAsync(client);

        for (var i = 0; i < 8; i++) await MovedAsync(client, id, direction);

        Assert.Equal(limit, Assert.Single(await StoredAsync()).Level);
    }

    [Fact]
    public async Task Actions_at_the_same_moment_all_count()
    {
        await PublishAsync();
        var (client, _) = await ReaderAsync();
        var id = await FirstEventIdAsync(client);

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => PreferAsync(client, id, "less")));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(-4, Assert.Single(await StoredAsync()).Level);
    }

    [Fact]
    public async Task Opposite_actions_on_events_sharing_topics_leave_no_neutral_level()
    {
        _app.World.Publish("ct24", "Zápas", 0, keywords: [("hokej", "topic"), ("sparta praha", "org"), ("extraliga", "topic")]);
        _app.World.Publish("novinky", "Posila", 1.5, keywords: [("přestup", "topic"), ("sparta praha", "org"), ("hokej", "topic")]);
        await _app.Pipeline.CollectAsync(Ct);
        var (client, _) = await ReaderAsync();
        var match = await EventAsync(client, "Zápas");
        var signing = await EventAsync(client, "Posila");

        var responses = await Task.WhenAll(Enumerable.Range(0, 3)
            .SelectMany(_ => new[] { PreferAsync(client, match, "more"), PreferAsync(client, signing, "less") }));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal([("extraliga", 3), ("přestup", -3)], await LearnedAsync(client));
        Assert.DoesNotContain(await StoredAsync(), p => p.Level == 0);
    }

    [Fact]
    public async Task Unknown_event_or_direction_is_refused()
    {
        await PublishAsync();
        var (client, _) = await ReaderAsync();
        var id = await FirstEventIdAsync(client);

        Assert.Equal(HttpStatusCode.NotFound, (await PreferAsync(client, 999999, "less")).StatusCode);
        foreach (var direction in new[] { "sideways", "" })
        {
            var response = await PreferAsync(client, id, direction);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("Neznámý směr.", await response.Content.ReadFromJsonAsync<string>(Ct));
        }

        Assert.Empty(await StoredAsync());
    }

    [Fact]
    public async Task Event_without_significance_cannot_be_preferred()
    {
        await PublishAsync();
        var (client, _) = await ReaderAsync();
        var id = await FirstEventIdAsync(client);
        await _app.QueryAsync(db => db.Clusters.Where(c => c.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Significance, (double?)null), Ct));

        Assert.Equal(HttpStatusCode.NotFound, (await PreferAsync(client, id, "less")).StatusCode);
        Assert.Empty(await StoredAsync());
    }

    [Fact]
    public async Task Topics_of_an_event_are_ordered_by_the_number_of_articles_carrying_them()
    {
        _app.World.Publish("ct24", "Přestup", 0, keywords: [("hokej", "topic"), ("sparta praha", "org")]);
        _app.World.Publish("novinky", "Posila", 0.1, keywords: [("sparta praha", "org")]);
        await _app.Pipeline.CollectAsync(Ct);
        var (client, _) = await ReaderAsync();
        var id = await FirstEventIdAsync(client);
        Assert.Equal(2, (int)(await GetAsync(client, $"/api/events/{id}"))!["articleCount"]!);

        Assert.Equal([("sparta praha", 1), ("hokej", 1)], await MovedAsync(client, id, "more"));
    }

    [Fact]
    public async Task Places_are_never_learned()
    {
        _app.World.Publish("ct24", "Doprava", 0, keywords: [("Praha", "place"), ("doprava", "topic")]);
        _app.World.Publish("novinky", "Brno", 1.5, keywords: [("Brno", "place")]);
        await _app.Pipeline.CollectAsync(Ct);
        var (client, _) = await ReaderAsync();

        Assert.Equal([("doprava", -1)], await MovedAsync(client, await EventAsync(client, "Doprava"), "less"));
        Assert.Empty(await MovedAsync(client, await EventAsync(client, "Brno"), "less"));

        Assert.Equal("doprava", Assert.Single(await StoredAsync()).Keyword);
    }

    [Fact]
    public async Task Reader_sees_and_forgets_what_was_learned()
    {
        _app.World.Publish("ct24", "Přestup", 0, keywords: [("sparta praha", "org"), ("hokej", "topic")]);
        _app.World.Publish("novinky", "Daně", 1.5, keywords: [("daně & odvody", "topic")]);
        await _app.Pipeline.CollectAsync(Ct);
        var (client, _) = await ReaderAsync();
        var transfer = await EventAsync(client, "Přestup");
        await MovedAsync(client, transfer, "less");
        await MovedAsync(client, transfer, "less");
        await MovedAsync(client, await EventAsync(client, "Daně"), "more");

        Assert.Equal([("hokej", -2), ("sparta praha", -2), ("daně & odvody", 1)], await LearnedAsync(client));

        var one = $"/api/profile/topics?keyword={Uri.EscapeDataString("daně & odvody")}";
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(one, Ct)).StatusCode);
        Assert.Equal([("hokej", -2), ("sparta praha", -2)], await LearnedAsync(client));
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(one, Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/api/profile/topics", Ct)).StatusCode);
        Assert.Empty(await LearnedAsync(client));
    }

    [Fact]
    public async Task Saving_the_profile_keeps_what_was_learned()
    {
        await PublishAsync();
        var (client, _) = await ReaderAsync();
        await MovedAsync(client, await FirstEventIdAsync(client), "less");

        (await client.PutAsJsonAsync("/api/profile", Profile(min: 4), Ct)).EnsureSuccessStatusCode();

        Assert.Equal([("rozpočet", -1)], await LearnedAsync(client));
    }

    [Fact]
    public async Task Preferences_belong_to_one_reader_and_go_with_the_profile()
    {
        await PublishAsync();
        var (first, _) = await ReaderAsync();
        var (second, _) = await ReaderAsync();
        await MovedAsync(first, await FirstEventIdAsync(first), "less");

        Assert.Empty(await LearnedAsync(second));
        (await second.DeleteAsync("/api/profile/topics", Ct)).EnsureSuccessStatusCode();
        Assert.Single(await StoredAsync());

        (await first.DeleteAsync("/api/profile", Ct)).EnsureSuccessStatusCode();
        Assert.Empty(await StoredAsync());
    }

    [Fact]
    public async Task Less_of_a_topic_hides_its_minor_events_and_keeps_the_important_ones()
    {
        _app.World.Publish("ct24", "Přestup", 0, 5.5, category: "sport", keywords: [("hokej", "topic")]);
        _app.World.Publish("novinky", "Zlato", 1.5, 8, category: "sport", keywords: [("hokej", "topic")]);
        _app.World.Publish("irozhlas", "Rozpočet", 3, 5.5);
        await _app.Pipeline.CollectAsync(Ct);
        var (client, _) = await ReaderAsync();
        var transfer = await EventAsync(client, "Přestup");

        for (var i = 0; i < 2; i++) await MovedAsync(client, transfer, "less");   // 5.5 × 0.90 = 4.95

        Assert.Equal(["Rozpočet", "Zlato"], (await TitlesAsync(client)).Order());
        Assert.Empty(await TitlesAsync(client, $"/api/events?q={Uri.EscapeDataString("Přestup")}"));
    }

    [Fact]
    public async Task More_of_a_topic_brings_in_events_under_the_bar()
    {
        _app.World.Publish("ct24", "Derby", 0, 6, category: "sport", keywords: [("hokej", "topic")]);
        _app.World.Publish("novinky", "Přípravný zápas", 1.5, 4.5, category: "sport", keywords: [("hokej", "topic")]);
        await _app.Pipeline.CollectAsync(Ct);
        var (client, _) = await ReaderAsync();
        Assert.Equal(["Derby"], await TitlesAsync(client));
        var derby = await EventAsync(client, "Derby");

        for (var i = 0; i < 3; i++) await MovedAsync(client, derby, "more");   // 4.5 × 1.15 = 5.175

        Assert.Equal(["Derby", "Přípravný zápas"], await TitlesAsync(client));
    }

    [Fact]
    public async Task A_preferred_topic_comes_first_within_its_category()
    {
        _app.World.Publish("ct24", "Fotbal", 0, 6, category: "sport", keywords: [("fotbal", "topic")]);
        _app.World.Publish("novinky", "Hokej", 1.5, 5.8, category: "sport", keywords: [("hokej", "topic")]);
        await _app.Pipeline.CollectAsync(Ct);
        var (client, _) = await ReaderAsync();
        Assert.Equal(["Fotbal", "Hokej"], await TitlesAsync(client));
        var hockey = await EventAsync(client, "Hokej");

        for (var i = 0; i < 2; i++) await MovedAsync(client, hockey, "more");   // 5.8 × 1.10 = 6.38

        Assert.Equal(["Hokej", "Fotbal"], await TitlesAsync(client));
        Assert.Equal(["Hokej", "Fotbal"], await TitlesAsync(client, "/api/events?category=sport"));
        Assert.Equal(["Hokej"], await TitlesAsync(client, "/api/events?category=sport&limit=1"));
    }

    [Fact]
    public async Task The_latest_of_equally_ranked_events_comes_first()
    {
        _app.World.Publish("ct24", "Starší", 0, 6, at: _app.World.Now.AddHours(-3));
        _app.World.Publish("novinky", "Novější", 1.5, 6, at: _app.World.Now.AddHours(-1));
        await _app.Pipeline.CollectAsync(Ct);
        var (client, _) = await ReaderAsync();

        Assert.Equal(["Novější", "Starší"], await TitlesAsync(client));
    }

    [Fact]
    public async Task Lifted_minor_events_do_not_push_an_important_one_out_of_its_section()
    {
        _app.World.Publish("ct24", "Zlato", 0, 6.6, category: "sport", keywords: [("hokej", "topic")]);
        string[] minor = ["Liga", "Pohár", "Reprezentace"];
        foreach (var (i, title) in minor.Index())
        {
            _app.World.Publish("novinky", title, 1.5 * (i + 1), 6.4, category: "sport", keywords: [("fotbal", "topic")]);
        }
        await _app.Pipeline.CollectAsync(Ct);
        var (client, key) = await ReaderAsync();
        await _app.ChangeAsync(db => db.TopicPreferences.Add(
            new TopicPreference { ProfileId = Guid.Parse(key), Keyword = "fotbal", Level = 6, UpdatedAt = _app.World.Now }));

        var titles = await TitlesAsync(client);

        Assert.Equal(3, titles.Length);
        Assert.Equal("Zlato", titles[0]);
        Assert.All(titles[1..], title => Assert.Contains(title, minor));
    }

    [Fact]
    public async Task Every_listed_event_names_the_topics_an_action_would_move()
    {
        _app.World.Publish("ct24", "Doprava", 0, 6, keywords: [("Praha", "place"), ("doprava", "topic"), ("dopravní podnik", "org")]);
        _app.World.Publish("novinky", "Brno", 1.5, 5.5, keywords: [("Brno", "place")]);
        await _app.Pipeline.CollectAsync(Ct);
        var (client, _) = await ReaderAsync();

        var events = (await GetAsync(client, "/api/events"))!.AsArray();

        Assert.Equal(2, events.Count);
        Assert.Equal(["doprava", "dopravní podnik"], events[0]!["topics"]!.AsArray().Select(t => (string)t!));
        Assert.Empty(events[1]!["topics"]!.AsArray());
    }

    [Theory]
    [InlineData("POST", "/api/events/1/preference")]
    [InlineData("GET", "/api/profile/topics")]
    [InlineData("DELETE", "/api/profile/topics")]
    public async Task Preferences_are_closed_without_access(string method, string url)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), url)
        {
            Content = method == "POST" ? JsonContent.Create(new { direction = "less" }) : null,
        };

        Assert.Equal(HttpStatusCode.Unauthorized, (await _app.CreateClient().SendAsync(request, Ct)).StatusCode);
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
