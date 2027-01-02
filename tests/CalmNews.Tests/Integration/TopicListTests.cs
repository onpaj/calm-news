using System.Text.Json.Nodes;
using CalmNews.Infrastructure.Data;
using static CalmNews.Tests.Integration.ApiCalls;

namespace CalmNews.Tests.Integration;

/// <summary>What the reader's topic levels do to the list of events.</summary>
public sealed class TopicListTests(Postgres postgres) : IAsyncDisposable
{
    private readonly TestApp _app = new(postgres);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    private Task<(HttpClient Client, string Key)> ReaderAsync() => ApiCalls.ReaderAsync(_app);

    private Task LearnAsync(string key, string keyword, int level) => _app.ChangeAsync(db => db.TopicPreferences.Add(
        new TopicPreference { ProfileId = Guid.Parse(key), Keyword = keyword, Level = level, UpdatedAt = _app.World.Now }));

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

    [Fact]
    public async Task Less_of_an_event_with_new_topics_does_not_raise_it()
    {
        _app.World.Publish("ct24", "Přestup", 0, 6.4, category: "sport",
            keywords: [("hokej", "topic"), ("přestup", "topic"), ("nhl", "org"), ("sparta praha", "org"), ("smlouva", "topic"), ("útočník", "topic")]);
        _app.World.Publish("novinky", "Fotbal", 1.5, 5.6, category: "sport", keywords: [("fotbal", "topic")]);
        await _app.Pipeline.CollectAsync(Ct);
        var (client, key) = await ReaderAsync();
        await LearnAsync(key, "hokej", -3);
        Assert.Equal(["Fotbal", "Přestup"], await TitlesAsync(client));   // 6.4 × 0.85 = 5.44

        await MovedAsync(client, await EventAsync(client, "Přestup"), "less");

        Assert.Equal(["Fotbal", "Přestup"], await TitlesAsync(client));   // 6.4 × 0.80 = 5.12
    }

    [Fact]
    public async Task Lifted_important_events_do_not_overtake_a_more_important_one()
    {
        _app.World.Publish("ct24", "Zlato", 0, 8, category: "sport", keywords: [("hokej", "topic")]);
        string[] lifted = ["Liga", "Pohár", "Reprezentace"];
        foreach (var (i, title) in lifted.Index())
        {
            _app.World.Publish("novinky", title, 1.5 * (i + 1), 6.5, category: "sport", keywords: [("fotbal", "topic")]);
        }
        await _app.Pipeline.CollectAsync(Ct);
        var (client, key) = await ReaderAsync();
        await LearnAsync(key, "fotbal", 6);   // 6.5 × 1.30 = 8.45

        var titles = await TitlesAsync(client);

        Assert.Equal(3, titles.Length);
        Assert.Equal("Zlato", titles[0]);
    }
}
