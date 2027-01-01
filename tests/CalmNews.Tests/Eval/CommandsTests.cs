using CalmNews.Core.Articles;
using CalmNews.Core.Llm;
using CalmNews.Core.Triage;
using CalmNews.Eval;
using CalmNews.Infrastructure.Feeds;

namespace CalmNews.Tests.Eval;

public sealed class CommandsTests : IDisposable
{
    private static readonly ModelSettings Settings = new("m", "low");
    private static readonly LlmUsage CallUsage = new(100, 10, 0);
    private readonly string _dir = Directory.CreateTempSubdirectory("calm-news-").FullName;
    private readonly Workspace _workspace;
    private readonly Commands _commands;

    public CommandsTests()
    {
        _workspace = new Workspace(_dir);
        _commands = new Commands(_workspace, TextWriter.Null);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string TriagePath => _workspace.RunPath("triage", new RunName("m", "low", TriagePrompt.Version));

    private IReadOnlyList<Article> WriteArticles(int count)
    {
        Article[] articles = [.. Enumerable.Range(0, count).Select(i => TestData.Article($"https://a.cz/{i}", title: $"Titulek-{i}."))];
        _workspace.WriteArticles(articles);
        return articles;
    }

    private void WriteVectors(IReadOnlyList<Article> articles)
    {
        var log = new ResultLog<EmbeddingRecord>(_workspace.EmbeddingsPath);
        for (var i = 0; i < articles.Count; i++)
        {
            var vector = new float[articles.Count];
            vector[i] = 1;
            log.Append(new EmbeddingRecord(articles[i].Url, vector));
        }
    }

    private void WriteScores(IEnumerable<Article> articles)
    {
        var log = new ResultLog<TriageRecord>(TriagePath);
        foreach (var article in articles) log.Append(new TriageRecord(article.Url, TestData.Score(), null, CallUsage));
    }

    private void SampleEvents(int count) => _commands.SampleEvents(Settings, 0.82, count, new Dictionary<string, double>());

    /// <summary>Answers every request; fails those the predicate picks.</summary>
    private sealed class ScriptedLlm(string reply, Func<LlmRequest, bool>? fails = null) : ILlmClient
    {
        private int _calls;

        public int Calls => _calls;

        public async Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct)
        {
            Interlocked.Increment(ref _calls);
            if (fails?.Invoke(request) == true) throw new LlmException("HTTP 400", CallUsage, null);
            await Task.Delay(20, ct);
            return new LlmResponse("end_turn", reply, CallUsage, []);
        }
    }

    private sealed class NoTexts : IFullTextClient
    {
        public Task<string?> FetchAsync(string url, CancellationToken ct) => Task.FromResult<string?>(null);
    }

    [Fact]
    public async Task Triage_pays_only_for_articles_without_a_score()
    {
        WriteArticles(5);
        var llm = new ScriptedLlm(TestData.TriageJson().ToJsonString());

        await _commands.TriageAsync(llm, Settings, 2, Ct);
        Assert.Equal(2, llm.Calls);
        await _commands.TriageAsync(llm, Settings, null, Ct);
        Assert.Equal(5, llm.Calls);
        await _commands.TriageAsync(llm, Settings, null, Ct);
        Assert.Equal(5, llm.Calls);
    }

    [Fact]
    public async Task One_failing_article_is_logged_and_does_not_stop_the_others()
    {
        WriteArticles(20);
        var llm = new ScriptedLlm(TestData.TriageJson().ToJsonString(), r => r.User.Contains("Titulek-7."));

        await _commands.TriageAsync(llm, Settings, null, Ct);

        var run = TriageRun.Load(TriagePath);
        Assert.Equal(19, run.Scores.Count);
        Assert.Contains("HTTP 400", Assert.Single(run.Errors));
        Assert.Equal(new LlmUsage(2_000, 200, 0), run.Usage);
    }

    [Fact]
    public async Task Stops_early_when_every_request_fails()
    {
        WriteArticles(200);
        var llm = new ScriptedLlm("", _ => true);

        var error = await Assert.ThrowsAsync<UserException>(() => _commands.TriageAsync(llm, Settings, null, Ct));

        Assert.Contains("HTTP 400", error.Message);
        Assert.True(llm.Calls < 50, $"{llm.Calls} calls");
    }

    [Fact]
    public async Task Regenerated_event_sheet_does_not_reuse_reviews_of_other_events()
    {
        var articles = WriteArticles(2);
        WriteVectors(articles);
        WriteScores(articles);
        SampleEvents(2);
        var before = Sheets.ReadEvents(_workspace.EventSheet);
        File.Delete(_workspace.EventSheet);
        SampleEvents(1);
        var again = Assert.Single(Sheets.ReadEvents(_workspace.EventSheet));

        Assert.NotEqual(before[0].EventId, before[1].EventId);
        Assert.Equal(before.Single(e => e.Urls.SequenceEqual(again.Urls)).EventId, again.EventId);

        var llm = new ScriptedLlm("{}");
        await _commands.ReviewAsync(llm, new NoTexts(), Settings, Ct);
        Assert.Equal(1, llm.Calls);
    }

    [Fact]
    public async Task Finished_review_is_not_paid_for_again()
    {
        WriteArticles(1);
        Sheets.Write(_workspace.EventSheet, [new EventRow { EventId = "e1", Urls = "https://a.cz/0" }]);
        var llm = new ScriptedLlm(Review.ReviewerTests.ReviewJson(["https://a.cz/0"], null).ToJsonString());

        await _commands.ReviewAsync(llm, new NoTexts(), Settings, Ct);
        await _commands.ReviewAsync(llm, new NoTexts(), Settings, Ct);

        Assert.Equal(1, llm.Calls);
    }

    [Fact]
    public void Events_are_not_picked_from_a_partial_triage()
    {
        var articles = WriteArticles(10);
        WriteVectors(articles);
        WriteScores(articles.Take(5));

        Assert.Contains("5 of 10", Assert.Throws<UserException>(() => SampleEvents(3)).Message);
    }
}
