using CalmNews.Core.Profiles;
using CalmNews.Core.Review;
using CalmNews.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CalmNews.Tests.Integration;

// Angles: cos 0.1 = 0.995 (same event), cos 0.75 = 0.73 (unclear), cos 1.5 = 0.07 (different).
public sealed class PipelineTests(Postgres postgres) : IAsyncDisposable
{
    private readonly TestApp _app = new(postgres);

    private World World => _app.World;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    private Task<List<Cluster>> ClustersAsync() =>
        _app.QueryAsync(db => db.Clusters.Include(c => c.Articles).OrderBy(c => c.Id).ToListAsync(Ct));

    private Task AddProfileAsync(string? email = "ctenar@example.com", Thresholds? thresholds = null) => _app.ChangeAsync(db =>
        db.Profiles.Add(new Profile { Id = Guid.NewGuid(), DigestEmail = email, Thresholds = thresholds ?? new Thresholds(), CreatedAt = World.Now }));

    [Fact]
    public async Task Articles_about_one_event_become_one_event()
    {
        World.Publish("ct24", "Rozpočet A", 0.0, 6);
        World.Publish("novinky", "Rozpočet B", 0.1, 5);
        World.Publish("irozhlas", "Hokej", 1.5, 2);

        await _app.Pipeline.CollectAsync(Ct);

        var clusters = await ClustersAsync();
        Assert.Equal([2, 1], clusters.Select(c => c.ArticleCount));
        Assert.Equal(6.5, clusters[0].Significance);
        Assert.Equal(2, clusters[0].SourceCount);
        Assert.StartsWith("Věcně: Rozpočet", clusters[0].NeutralTitle);
        Assert.All(clusters.SelectMany(c => c.Articles), a => Assert.Equal(ArticleStatus.Triaged, a.Status));
    }

    [Fact]
    public async Task Photo_address_is_stored_with_the_article()
    {
        World.Publish("ct24", "S fotkou", 0, image: "https://i.test/a.jpg");
        World.Publish("novinky", "Bez fotky", 1.5);
        await _app.Pipeline.CollectAsync(Ct);

        var images = await _app.QueryAsync(db => db.Articles.ToDictionaryAsync(a => a.Title, a => a.ImageUrl, Ct));
        Assert.Equal("https://i.test/a.jpg", images["S fotkou"]);
        Assert.Null(images["Bez fotky"]);
    }

    [Fact]
    public async Task Sources_with_tiny_pictures_are_marked() =>
        Assert.Equal(["BBC World", "iROZHLAS"], (await _app.QueryAsync(db =>
            db.Sources.Where(s => s.HasTinyImages).Select(s => s.Name).ToListAsync(Ct))).Order(StringComparer.Ordinal));

    [Fact]
    public async Task Migration_marks_tiny_pictures_of_sources_already_in_the_database()
    {
        var marked = await _app.QueryAsync(async db =>
        {
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync("EventReads", Ct);
            await migrator.MigrateAsync(cancellationToken: Ct);
            return await db.Sources.Where(s => s.HasTinyImages).Select(s => s.Name).ToListAsync(Ct);
        });

        Assert.Equal(["BBC World", "iROZHLAS"], marked.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Running_again_pays_for_nothing_new()
    {
        World.Publish("ct24", "Rozpočet", 0);
        await _app.Pipeline.CollectAsync(Ct);
        await _app.Pipeline.CollectAsync(Ct);

        Assert.Single(World.Triages);
        Assert.Equal(1, await _app.QueryAsync(db => db.LlmUsage.Where(u => u.Stage == "embedding").SumAsync(u => u.Calls, Ct)));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    public async Task Unclear_similarity_is_decided_by_triage(bool joins, int expectedClusters)
    {
        World.JoinsCandidates = joins;
        World.Publish("ct24", "Povodně", 0, at: World.Now.AddHours(-2));
        World.Publish("novinky", "Evakuace", 0.75, at: World.Now.AddHours(-1));
        World.Publish("irozhlas", "Evakuace podruhé", 0.76);

        await _app.Pipeline.CollectAsync(Ct);

        var clusters = await ClustersAsync();
        Assert.Equal(expectedClusters, clusters.Count);
        Assert.Equal(3, clusters.Sum(c => c.ArticleCount));
    }

    [Fact]
    public async Task Roundup_belongs_to_no_event()
    {
        World.Publish("ct24", "Povodně", 0, at: World.Now.AddHours(-2));
        World.Publish("denikn", "Ranní přehled", 0.1, type: "roundup");

        await _app.Pipeline.CollectAsync(Ct);

        Assert.Equal(1, Assert.Single(await ClustersAsync()).ArticleCount);
    }

    [Fact]
    public async Task Articles_survive_an_outage_of_the_model()
    {
        World.Publish("ct24", "Povodně", 0);
        World.Publish("novinky", "Volby", 1.5);
        World.IsLlmDown = true;
        for (var i = 0; i < 5; i++) await _app.Pipeline.CollectAsync(Ct);
        World.IsLlmDown = false;
        await _app.Pipeline.CollectAsync(Ct);

        Assert.All(await ClustersAsync(), c => Assert.NotNull(c.Significance));
        Assert.Equal(2, World.Triages.Count);
    }

    [Fact]
    public async Task Single_new_article_survives_an_outage_of_the_model()
    {
        World.Publish("ct24", "Povodně", 0);
        World.IsLlmDown = true;
        for (var i = 0; i < 5; i++) await _app.Pipeline.CollectAsync(Ct);
        World.IsLlmDown = false;
        await _app.Pipeline.CollectAsync(Ct);

        Assert.NotNull(Assert.Single(await ClustersAsync()).Significance);
    }

    [Fact]
    public async Task Article_refused_while_others_pass_gets_another_chance_later()
    {
        World.Publish("ct24", "Povodně", 0);
        World.Publish("novinky", "Volby", 1.5);
        World.FailsFor = "Volby";
        await _app.Pipeline.CollectAsync(Ct);
        World.FailsFor = null;
        await _app.Pipeline.CollectAsync(Ct);

        Assert.All(await ClustersAsync(), c => Assert.NotNull(c.Significance));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task Review_outage_costs_nothing_unless_it_may_have_been_billed(bool isFree, bool isReviewedLater)
    {
        World.Publish("ct24", "Povodně", 0, 8);
        await _app.Pipeline.CollectAsync(Ct);
        World.IsLlmDown = true;
        World.IsFailureFree = isFree;
        for (var i = 0; i < 4; i++) await _app.Pipeline.ReviewAsync(Ct);
        World.IsLlmDown = false;
        await _app.Pipeline.ReviewAsync(Ct);

        Assert.Equal(isReviewedLater ? 1 : 0, World.Reviews.Count);
    }

    [Fact]
    public async Task Event_from_a_digest_that_never_went_out_is_in_the_next_one()
    {
        World.Publish("ct24", "Povodně", 0, 8, at: World.Now.AddHours(1).AddMinutes(30));
        World.Now = World.Now.AddHours(2);
        await _app.Pipeline.CollectAsync(Ct);
        await AddProfileAsync();
        World.IsEmailDown = true;
        await _app.Pipeline.DigestAsync(Ct);
        World.IsEmailDown = false;
        World.Now = World.Now.AddHours(23).AddMinutes(20);
        await _app.Pipeline.DigestAsync(Ct);

        Assert.Contains("Povodně", Assert.Single(World.Emails).Content.Text);
    }

    [Fact]
    public async Task Event_split_in_two_is_merged_and_digest_remembers_it()
    {
        World.Publish("ct24", "Povodně", 0, 8);
        World.Publish("novinky", "Volby", 1.5, 8);
        await _app.Pipeline.CollectAsync(Ct);
        await AddProfileAsync();
        World.Now = World.Now.AddHours(2);
        await _app.Pipeline.DigestAsync(Ct);
        var (first, second) = ((await ClustersAsync())[0].Id, (await ClustersAsync())[1].Id);
        // Move the second event next to the first one, as if its articles had turned out to be about the same thing.
        await _app.QueryAsync(async db =>
        {
            var vector = (await db.Clusters.AsNoTracking().SingleAsync(c => c.Id == first, Ct)).Centroid;
            await db.Articles.ExecuteUpdateAsync(s => s.SetProperty(a => a.Embedding, vector), Ct);
            return await db.Clusters.ExecuteUpdateAsync(s => s.SetProperty(c => c.Centroid, vector).SetProperty(c => c.UpdatedAt, World.Now.ToUniversalTime()), Ct);
        });

        await _app.Pipeline.CollectAsync(Ct);

        var merged = Assert.Single(await ClustersAsync());
        Assert.Equal((first, 2, 2), (merged.Id, merged.ArticleCount, merged.SourceCount));
        var digest = await _app.QueryAsync(db => db.Digests.SingleAsync(Ct));
        Assert.DoesNotContain(second, digest.ClusterIds);
    }

    [Fact]
    public async Task Review_stays_within_the_daily_limit_and_starts_with_the_most_important()
    {
        string[] feeds = ["ct24", "novinky", "irozhlas", "denikn", "e15"];
        for (var i = 0; i < feeds.Length; i++) World.Publish(feeds[i], $"Událost {i}", i * 1.2, 6.5 + i * 0.5);
        await _app.Pipeline.CollectAsync(Ct);

        await _app.Pipeline.ReviewAsync(Ct);
        await _app.Pipeline.ReviewAsync(Ct);

        Assert.Equal(3, World.Reviews.Count);
        Assert.Contains("Událost 4", World.Reviews[0].User);
        Assert.Contains("Plný text", World.Reviews[0].User);
        var reviewed = (await ClustersAsync()).Where(c => c.Verdict == Verdict.Confirmed).ToList();
        Assert.Equal(3, reviewed.Count);
        Assert.All(reviewed, c => Assert.Equal("Ověřený titulek", c.NeutralTitle));
    }

    [Fact]
    public async Task Developing_event_is_reviewed_again_after_six_hours()
    {
        World.Verdict = "developing";
        World.Publish("ct24", "Povodně", 0, 8);
        await _app.Pipeline.CollectAsync(Ct);
        await _app.Pipeline.ReviewAsync(Ct);
        await _app.Pipeline.ReviewAsync(Ct);
        Assert.Single(World.Reviews);

        World.Now = World.Now.AddHours(6);
        await _app.Pipeline.ReviewAsync(Ct);

        Assert.Equal(2, World.Reviews.Count);
    }

    [Fact]
    public async Task Digest_goes_out_once_a_day_at_the_chosen_hour_and_never_repeats_an_event()
    {
        World.Publish("ct24", "Povodně", 0, 8);
        World.Publish("novinky", "Drobnost", 1.5, 2);
        await _app.Pipeline.CollectAsync(Ct);
        await AddProfileAsync();

        // 5:30 UTC is 6:30 in Prague, half an hour too early.
        World.Now = World.Now.AddMinutes(30);
        await _app.Pipeline.DigestAsync(Ct);
        Assert.Empty(World.Emails);

        World.Now = World.Now.AddMinutes(30);
        await _app.Pipeline.DigestAsync(Ct);
        await _app.Pipeline.DigestAsync(Ct);
        var (to, content) = Assert.Single(World.Emails);
        Assert.Equal("ctenar@example.com", to);
        Assert.Equal("Přehled 4. ledna", content.Subject);
        Assert.Contains("Věcně: Povodně", content.Text);
        Assert.DoesNotContain("Drobnost", content.Text);

        World.Now = World.Now.AddHours(23).AddMinutes(20);
        World.Publish("ct24", "Volby", 1.5, 8);
        await _app.Pipeline.CollectAsync(Ct);
        World.Now = World.Now.AddMinutes(40);
        await _app.Pipeline.DigestAsync(Ct);
        Assert.Equal(2, World.Emails.Count);
        Assert.Contains("Volby", World.Emails[1].Content.Text);
        Assert.DoesNotContain("Povodně", World.Emails[1].Content.Text);
    }

    /// <summary>Events at 6:30 UTC, collected and digested at 7:00 for a reader who puts sport first.</summary>
    private async Task SendDigestOfEconomyAndSportAsync()
    {
        World.PublishEconomyAndSport(at: World.Now.AddHours(1).AddMinutes(30));
        World.Now = World.Now.AddHours(2);
        await _app.Pipeline.CollectAsync(Ct);
        await AddProfileAsync(thresholds: new Thresholds { CategoryOrder = ["sport", "economy"] });
        await _app.Pipeline.DigestAsync(Ct);
    }

    [Fact]
    public async Task Digest_has_three_events_per_category_under_headings_in_the_readers_order()
    {
        await SendDigestOfEconomyAndSportAsync();

        var text = Assert.Single(World.Emails).Content.Text;
        string[] expected = ["SPORT", "Hokej", "EKONOMIKA", "Inflace", "Koruna", "Mzdy"];
        var positions = expected.Select(part => text.IndexOf(part, StringComparison.Ordinal)).ToList();
        Assert.DoesNotContain(-1, positions);
        Assert.Equal(positions.Order(), positions);
        Assert.DoesNotContain("Úrokové sazby", text);
    }

    [Fact]
    public async Task Event_left_out_of_a_full_section_comes_the_next_day()
    {
        await SendDigestOfEconomyAndSportAsync();
        World.Now = World.Now.AddHours(23).AddMinutes(20);
        await _app.Pipeline.DigestAsync(Ct);

        Assert.Equal(2, World.Emails.Count);
        var text = World.Emails[1].Content.Text;
        Assert.Contains("Úrokové sazby", text);
        Assert.All(["Inflace", "Koruna", "Mzdy", "Hokej"], title => Assert.DoesNotContain(title, text));
    }

    [Fact]
    public async Task Stored_digest_is_sent_whole_even_with_more_events_in_a_category()
    {
        World.PublishEconomyAndSport();
        await _app.Pipeline.CollectAsync(Ct);
        await AddProfileAsync();
        World.Now = World.Now.AddHours(2);
        await _app.ChangeAsync(db => db.Digests.Add(new Digest
        {
            ProfileId = db.Profiles.Single().Id,
            Date = new DateOnly(2027, 1, 4),
            CreatedAt = World.Now,
            ClusterIds = [.. db.Clusters.Select(c => c.Id)],
        }));

        await _app.Pipeline.DigestAsync(Ct);

        var text = Assert.Single(World.Emails).Content.Text;
        Assert.All(["Inflace", "Koruna", "Mzdy", "Úrokové sazby", "Hokej"], title => Assert.Contains(title, text));
    }

    private Task LearnAsync(string keyword, int level) => _app.ChangeAsync(db => db.TopicPreferences.Add(
        new TopicPreference { ProfileId = db.Profiles.Single().Id, Keyword = keyword, Level = level, UpdatedAt = World.Now }));

    private static void AssertInOrder(string text, params string[] parts)
    {
        var positions = parts.Select(part => text.IndexOf(part, StringComparison.Ordinal)).ToList();
        Assert.DoesNotContain(-1, positions);
        Assert.Equal(positions.Order(), positions);
    }

    [Fact]
    public async Task Digest_follows_what_the_reader_asked_for_less_of()
    {
        World.Publish("ct24", "Přestup", 0, 5.5, category: "sport", keywords: [("hokej", "topic")]);
        World.Publish("novinky", "Zlato", 1.5, 8, category: "sport", keywords: [("hokej", "topic")]);
        World.Publish("irozhlas", "Rozpočet", 3, 5.5);
        await _app.Pipeline.CollectAsync(Ct);
        await AddProfileAsync();
        await LearnAsync("hokej", -2);
        World.Now = World.Now.AddHours(2);

        await _app.Pipeline.DigestAsync(Ct);

        var text = Assert.Single(World.Emails).Content.Text;
        Assert.Contains("Zlato", text);
        Assert.Contains("Rozpočet", text);
        Assert.DoesNotContain("Přestup", text);
    }

    [Fact]
    public async Task Stored_digest_keeps_its_order_inside_sections_and_follows_the_current_order_of_categories()
    {
        World.Publish("ct24", "Fotbal", 0, 6, category: "sport", keywords: [("fotbal", "topic")]);
        World.Publish("novinky", "Hokej", 1.5, 5.8, category: "sport", keywords: [("hokej", "topic")]);
        World.Publish("irozhlas", "Rozpočet", 3, 5.5);
        await _app.Pipeline.CollectAsync(Ct);
        await AddProfileAsync(thresholds: new Thresholds { CategoryOrder = ["economy", "sport"] });
        await LearnAsync("hokej", 2);   // 5.8 × 1.10 = 6.38
        World.Now = World.Now.AddHours(2);
        World.IsEmailDown = true;
        await _app.Pipeline.DigestAsync(Ct);
        Assert.Empty(World.Emails);

        // What the reader changes before the digest goes out moves its sections, not the events inside them.
        await _app.ChangeAsync(db =>
        {
            db.Profiles.Single().Thresholds = new Thresholds { CategoryOrder = ["sport", "economy"] };
            db.TopicPreferences.RemoveRange(db.TopicPreferences);
        });
        World.IsEmailDown = false;
        await _app.Pipeline.DigestAsync(Ct);

        AssertInOrder(Assert.Single(World.Emails).Content.Text, "SPORT", "Hokej", "Fotbal", "EKONOMIKA", "Rozpočet");
    }

    [Fact]
    public async Task Event_stored_twice_in_a_digest_is_sent_once()
    {
        World.Publish("ct24", "Povodně", 0, 8);
        await _app.Pipeline.CollectAsync(Ct);
        await AddProfileAsync();
        World.Now = World.Now.AddHours(2);
        // Merging two events of one digest leaves the same id in it twice.
        await _app.ChangeAsync(db => db.Digests.Add(new Digest
        {
            ProfileId = db.Profiles.Single().Id,
            Date = new DateOnly(2027, 1, 4),
            CreatedAt = World.Now,
            ClusterIds = [db.Clusters.Single().Id, db.Clusters.Single().Id],
        }));

        await _app.Pipeline.DigestAsync(Ct);

        var text = Assert.Single(World.Emails).Content.Text;
        Assert.Equal(2, text.Split("Věcně: Povodně").Length);
    }

    [Fact]
    public async Task Unsent_digest_is_sent_when_email_works_again()
    {
        World.Publish("ct24", "Povodně", 0, 8);
        await _app.Pipeline.CollectAsync(Ct);
        await AddProfileAsync();
        World.Now = World.Now.AddHours(2);
        World.IsEmailDown = true;
        await _app.Pipeline.DigestAsync(Ct);
        World.IsEmailDown = false;
        await _app.Pipeline.DigestAsync(Ct);

        Assert.Single(World.Emails);
    }

    [Fact]
    public async Task Retention_removes_old_events_but_keeps_running_ones_whole()
    {
        World.Publish("ct24", "Stará", 1.5, at: World.Now.AddHours(-1));
        World.Publish("ct24", "Běžící", 0, at: World.Now.AddHours(-1));
        await _app.Pipeline.CollectAsync(Ct);
        await _app.QueryAsync(db => db.Clusters.Where(c => c.Articles.Any(a => a.Title == "Běžící"))
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.LastArticleAt, World.Now.AddDays(20)), Ct));

        World.Now = World.Now.AddDays(31);
        await _app.Pipeline.RetentionAsync(Ct);

        Assert.Equal("Běžící", Assert.Single(Assert.Single(await ClustersAsync()).Articles).Title);
        Assert.Equal(1, await _app.QueryAsync(db => db.ArticleScores.CountAsync(Ct)));
    }
}
