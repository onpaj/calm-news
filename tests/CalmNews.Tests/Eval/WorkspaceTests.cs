using CalmNews.Core.Evaluation;
using CalmNews.Core.Llm;
using CalmNews.Core.Review;
using CalmNews.Eval;

namespace CalmNews.Tests.Eval;

public sealed class WorkspaceTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("calm-news-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Results_survive_a_restart_and_a_later_success_replaces_a_failure()
    {
        var path = Path.Combine(_dir, "triage.m.low.t1.jsonl");
        new ResultLog<TriageRecord>(path).Append(new TriageRecord("u", null, "refusal", new LlmUsage(10, 1, 0)));
        new ResultLog<TriageRecord>(path).Append(new TriageRecord("u", TestData.Score(7), null, new LlmUsage(10, 1, 0)));

        var run = TriageRun.Load(path);

        Assert.Equal(7, run.Scores["u"].Significance);
        Assert.Equal(new LlmUsage(20, 2, 0), run.Usage);
        Assert.Equal("m", run.Name.Model);
        Assert.Equal("economy", run.Scores["u"].MainCategory);
    }

    [Fact]
    public void Line_cut_off_by_a_crash_is_dropped_and_the_log_stays_usable()
    {
        var path = Path.Combine(_dir, "embeddings.jsonl");
        new ResultLog<EmbeddingRecord>(path).Append(new EmbeddingRecord("a", [1]));
        File.AppendAllText(path, "{\"url\":\"b\",\"vec");

        Assert.Equal(["a"], new ResultLog<EmbeddingRecord>(path).Read().Select(r => r.Url));
        new ResultLog<EmbeddingRecord>(path).Append(new EmbeddingRecord("c", [1]));
        Assert.Equal(["a", "c"], new ResultLog<EmbeddingRecord>(path).Read().Select(r => r.Url));
    }

    [Fact]
    public void Repeated_failure_of_one_article_counts_once()
    {
        var path = Path.Combine(_dir, "triage.m.low.t1.jsonl");
        var log = new ResultLog<TriageRecord>(path);
        log.Append(new TriageRecord("u", null, "první", LlmUsage.Zero));
        log.Append(new TriageRecord("u", null, "druhá", LlmUsage.Zero));

        Assert.Contains("druhá", Assert.Single(TriageRun.Load(path).Errors));
    }

    [Fact]
    public void Missing_column_and_blank_rows_are_handled()
    {
        var broken = Path.Combine(_dir, "broken.csv");
        File.WriteAllText(broken, "Foo;Bar\n1;2\n");
        Assert.Throws<UserException>(() => Sheets.ReadEvents(broken));

        var blank = Path.Combine(_dir, "blank.csv");
        Sheets.Write(blank, [new EventRow { EventId = "e1", Urls = "u" }, new EventRow()]);
        Assert.Single(Sheets.ReadEvents(blank));
    }

    [Fact]
    public void Article_labels_round_trip_and_unlabelled_rows_are_left_out()
    {
        var path = Path.Combine(_dir, "a.csv");
        Sheets.Write(path, [
            new ArticleRow { Significance = "high", Category = "economy", Sensational = "no", Title = "Žluťoučký; \"kůň\"", Url = "1" },
            new ArticleRow { Title = "neoznačený", Url = "2" },
        ]);

        Assert.Equal([new ArticleLabel("1", SignificanceBand.High, "economy", false)], Sheets.ReadArticleLabels(path));
    }

    [Theory]
    [InlineData("vysoká", "economy", "no")]
    [InlineData("high", "ekonomika", "no")]
    [InlineData("high", "economy", "")]
    [InlineData("2", "economy", "no")]
    public void Wrong_or_partial_label_names_the_row(string significance, string category, string sensational)
    {
        var path = Path.Combine(_dir, "a.csv");
        Sheets.Write(path, [new ArticleRow { Significance = significance, Category = category, Sensational = sensational, Url = "1" }]);

        Assert.Contains("řádek 2", Assert.Throws<UserException>(() => Sheets.ReadArticleLabels(path)).Message);
    }

    [Fact]
    public void Refuses_to_overwrite_a_labelling_sheet()
    {
        var path = Path.Combine(_dir, "a.csv");
        Sheets.Write(path, [new ArticleRow { Url = "1" }]);

        Assert.Throws<UserException>(() => Sheets.Write(path, [new ArticleRow { Url = "2" }]));
    }

    [Fact]
    public void Event_rows_keep_their_urls_and_expected_verdict()
    {
        var path = Path.Combine(_dir, "e.csv");
        Sheets.Write(path, [new EventRow { EventId = "e1", ExpectedVerdict = "single_source", Urls = "https://a.cz/1 https://b.cz/2" }]);

        var item = Assert.Single(Sheets.ReadEvents(path));

        Assert.Equal(["https://a.cz/1", "https://b.cz/2"], item.Urls);
        Assert.Equal(Verdict.SingleSource, item.Expected);
    }

    [Fact]
    public void Report_compares_with_targets_and_projects_monthly_cost()
    {
        var name = new RunName("claude-haiku-5-5", "low", "t1");
        var run = new TriageRun(name, new Dictionary<string, Core.Triage.TriageScore> { ["1"] = TestData.Score(8) }, [], new LlmUsage(2_000, 500, 0));

        var report = Report.Triage([new ArticleLabel("1", SignificanceBand.High, "economy", false)], [run]);

        Assert.Contains("claude-haiku-5-5", report);
        Assert.Contains("100 %", report);
        // (2000 × 0.10 + 500 × 0.50) / 1M × 1200 articles × 30 days
        Assert.Contains("16.20 USD", report);
    }
}
