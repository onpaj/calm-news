using System.Collections.Concurrent;
using CalmNews.Core.Llm;
using CalmNews.Infrastructure.Data;
using CalmNews.Infrastructure.Llm;
using CalmNews.Infrastructure.Pipeline;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CalmNews.Tests.Integration;

// Angles: cos 1.5 = 0.07, so articles at 0 and 1.5 are about different events.
public sealed class WorkerPipelineTests(Postgres postgres) : IAsyncDisposable
{
    private static readonly (string, string) WithWorkerKey = ("Worker:Key", "test-worker-key");
    private static readonly (string, string) WithoutFallback = ("Pipeline:ApiFallback", "false");

    // Long enough for a slow machine. Nothing waits this long unless the test is about to fail.
    private static readonly TimeSpan ClaimWait = TimeSpan.FromSeconds(20);

    // Longer than the worker counts as connected after it was last seen.
    private static readonly TimeSpan WorkerForgotten = TimeSpan.FromMinutes(2);

    private TestApp _app = null!;

    private World World => _app.World;
    private WorkerHub Hub => _app.Services.GetRequiredService<WorkerHub>();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    private void StartApp(params (string Name, string Value)[] settings) =>
        _app = new TestApp(postgres, settings.ToDictionary(s => s.Name, s => s.Value));

    private FakeWorker ConnectWorker() => ConnectWorker(Scored);

    private FakeWorker ConnectWorker(Func<LlmRequest, WorkerResult> answer) => new(Hub, answer);

    private WorkerResult Scored(LlmRequest request) => new(World.Answer(request));

    private static WorkerResult Failed(WorkerFailureKind kind) => new(Failure: new WorkerFailure(kind, "reason"));

    private Task<List<ArticleEntity>> ArticlesAsync() =>
        _app.QueryAsync(db => db.Articles.AsNoTracking().OrderBy(a => a.Id).ToListAsync(Ct));

    private Task<List<Cluster>> ClustersAsync() =>
        _app.QueryAsync(db => db.Clusters.AsNoTracking().OrderBy(c => c.Id).ToListAsync(Ct));

    /// <summary>Stages of the two Claude steps with their calls, such as "triage 2".</summary>
    private Task<List<string>> UsageAsync() => _app.QueryAsync(db => db.LlmUsage
        .Where(u => u.Stage != "embedding").OrderBy(u => u.Stage).Select(u => u.Stage + " " + u.Calls).ToListAsync(Ct));

    /// <summary>Publishes one article per title and leaves them all waiting for triage.</summary>
    private async Task PublishWaitingAsync(params string[] titles)
    {
        for (var i = 0; i < titles.Length; i++) World.Publish("ct24", titles[i], i * 1.5, at: World.Now.AddHours(i - titles.Length));
        World.IsLlmDown = true;
        await _app.Pipeline.CollectAsync(Ct);
        World.IsLlmDown = false;
    }

    /// <summary>One run of the step alone. Collecting may run it again, and by then the work may be routed differently.</summary>
    private async Task TriageOnceAsync()
    {
        await using var scope = _app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<TriageStep>().RunAsync(Ct);
    }

    private int LogCount(string name) => _app.Logs.Count(l => l.Event == name);

    private void AssertNoApiCall()
    {
        Assert.Empty(World.Triages);
        Assert.Empty(World.Reviews);
    }

    private void AssertNoAlert()
    {
        Assert.Equal(0, LogCount("StepFailed"));
        Assert.Equal(0, LogCount("BudgetNearlySpent"));
    }

    [Fact]
    public async Task Connected_worker_does_the_work_and_the_api_is_not_called()
    {
        StartApp(WithWorkerKey);
        World.Publish("ct24", "Povodně", 0, 8);
        await using var worker = ConnectWorker();

        await _app.Pipeline.CollectAsync(Ct);
        await _app.Pipeline.ReviewAsync(Ct);

        Assert.Equal(ArticleStatus.Triaged, Assert.Single(await ArticlesAsync()).Status);
        Assert.NotNull(Assert.Single(await ClustersAsync()).ReviewedAt);
        AssertNoApiCall();
        Assert.Equal(["review-local 1", "triage-local 1"], await UsageAsync());
    }

    [Fact]
    public async Task Without_a_worker_the_api_does_the_work()
    {
        StartApp(WithWorkerKey);
        World.Publish("ct24", "Povodně", 0, 8);

        await _app.Pipeline.CollectAsync(Ct);
        await _app.Pipeline.ReviewAsync(Ct);

        Assert.NotNull(Assert.Single(await ClustersAsync()).ReviewedAt);
        Assert.Equal(["review 1", "triage 1"], await UsageAsync());
    }

    [Fact]
    public async Task Without_worker_and_fallback_the_work_waits_quietly()
    {
        StartApp(WithWorkerKey, WithoutFallback);
        World.Publish("ct24", "Povodně", 0, 8);

        await _app.Pipeline.CollectAsync(Ct);

        var waiting = Assert.Single(await ArticlesAsync());
        Assert.Equal((ArticleStatus.Clustered, 0), (waiting.Status, waiting.Attempts));
        AssertNoApiCall();
        AssertNoAlert();

        await using var worker = ConnectWorker();
        await _app.Pipeline.CollectAsync(Ct);

        Assert.Equal(ArticleStatus.Triaged, Assert.Single(await ArticlesAsync()).Status);
    }

    [Fact]
    public async Task Without_worker_and_fallback_a_due_review_waits_quietly()
    {
        StartApp(WithWorkerKey, WithoutFallback);
        World.Publish("ct24", "Povodně", 0, 8);
        await using (ConnectWorker()) await _app.Pipeline.CollectAsync(Ct);
        World.Now += WorkerForgotten;

        await _app.Pipeline.ReviewAsync(Ct);

        var waiting = Assert.Single(await ClustersAsync());
        Assert.Equal((null, 0), (waiting.ReviewedAt, waiting.ReviewFailures));
        AssertNoApiCall();
        AssertNoAlert();

        await using var worker = ConnectWorker();
        await _app.Pipeline.ReviewAsync(Ct);

        Assert.NotNull(Assert.Single(await ClustersAsync()).ReviewedAt);
    }

    [Fact]
    public async Task Fallback_off_is_respected_without_a_worker_key()
    {
        StartApp(WithoutFallback);
        World.Publish("ct24", "Povodně", 0, 8);

        await _app.Pipeline.CollectAsync(Ct);
        // Nobody may score the event, and without a score no review would be due.
        await _app.QueryAsync(db => db.Clusters.ExecuteUpdateAsync(s => s.SetProperty(c => c.Significance, 8), Ct));
        await _app.Pipeline.ReviewAsync(Ct);

        Assert.Equal(ArticleStatus.Clustered, Assert.Single(await ArticlesAsync()).Status);
        Assert.Null(Assert.Single(await ClustersAsync()).ReviewedAt);
        AssertNoApiCall();
    }

    [Fact]
    public async Task Article_the_worker_answered_unusably_is_not_passed_to_the_api()
    {
        StartApp(WithWorkerKey);
        await PublishWaitingAsync("Povodně");
        var unusable = new WorkerResult(new LlmResponse("max_tokens", "", new LlmUsage(100, 10, 0), []));
        var results = new Queue<WorkerResult>([unusable, Failed(WorkerFailureKind.Limit)]);
        await using var worker = ConnectWorker(_ => results.Dequeue());

        await TriageOnceAsync();

        Assert.Equal(2, worker.Requests.Count);
        AssertNoApiCall();
        Assert.Equal(["triage-local 1"], await UsageAsync());
        var article = Assert.Single(await ArticlesAsync());
        Assert.Equal((ArticleStatus.Clustered, 1), (article.Status, article.Attempts));
    }

    [Fact]
    public async Task Api_outage_behind_the_worker_is_reported_and_not_blamed_on_the_article()
    {
        StartApp(WithWorkerKey);
        await PublishWaitingAsync("Povodně", "Volby");
        var reportedBefore = LogCount("StepFailed");
        World.IsLlmDown = true;
        Hub.Touch();

        var triaging = TriageOnceAsync();
        var (first, second) = await ClaimTwoAsync();
        Assert.True(Hub.Complete(first.Id, Scored(first.Request)));
        Assert.True(Hub.Complete(second.Id, Failed(WorkerFailureKind.Limit)));
        await triaging;

        var articles = await ArticlesAsync();
        Assert.Single(articles, a => a.Status == ArticleStatus.Triaged);
        var waiting = Assert.Single(articles, a => a.Status == ArticleStatus.Clustered);
        Assert.Equal((0, null), (waiting.Attempts, waiting.LastError));
        Assert.Equal(1, LogCount("StepFailed") - reportedBefore);
    }

    [Fact]
    public async Task Api_outage_during_triage_is_reported()
    {
        StartApp();
        await PublishWaitingAsync("Povodně");

        Assert.Contains(_app.Logs, l => l is { Level: LogLevel.Error, Event: "StepFailed" } && l.Message.StartsWith("Triage API", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Api_outage_during_review_is_reported()
    {
        StartApp();
        World.Publish("ct24", "Povodně", 0, 8);
        await _app.Pipeline.CollectAsync(Ct);
        World.IsLlmDown = true;

        await _app.Pipeline.ReviewAsync(Ct);

        var failure = Assert.Single(_app.Logs, l => l.Event == "StepFailed");
        Assert.Equal(LogLevel.Error, failure.Level);
        Assert.StartsWith("Review API", failure.Message);
    }

    [Fact]
    public async Task Spent_local_ceiling_hands_over_to_the_api()
    {
        StartApp(WithWorkerKey, ("Pipeline:MaxLocalTriagesPerDay", "1"));
        World.Publish("ct24", "Povodně", 0);
        World.Publish("novinky", "Volby", 1.5);
        await using var worker = ConnectWorker();

        await _app.Pipeline.CollectAsync(Ct);

        Assert.All(await ArticlesAsync(), a => Assert.Equal(ArticleStatus.Triaged, a.Status));
        Assert.Equal(["triage 1", "triage-local 1"], await UsageAsync());
    }

    [Fact]
    public async Task Batch_falling_back_to_the_api_stays_within_the_paid_ceiling()
    {
        StartApp(WithWorkerKey, ("Pipeline:MaxTriagesPerDay", "1"));
        World.Publish("ct24", "Povodně", 0);
        World.Publish("novinky", "Volby", 1.5);
        await using var worker = ConnectWorker(_ => Failed(WorkerFailureKind.Limit));

        await _app.Pipeline.CollectAsync(Ct);

        Assert.Single(World.Triages);
        Assert.Equal(["triage 1"], await UsageAsync());
    }

    [Fact]
    public async Task Local_work_does_not_use_up_the_paid_ceiling()
    {
        StartApp(WithWorkerKey, ("Pipeline:MaxReviewsPerDay", "1"));
        World.Publish("ct24", "Povodně", 0, 8);
        World.Publish("novinky", "Volby", 1.5, 8);
        await using var worker = ConnectWorker();

        await _app.Pipeline.CollectAsync(Ct);
        await _app.Pipeline.ReviewAsync(Ct);

        var clusters = await ClustersAsync();
        Assert.Equal(2, clusters.Count);
        Assert.All(clusters, c => Assert.NotNull(c.ReviewedAt));
        AssertNoAlert();
    }

    [Fact]
    public async Task Failed_local_review_counts_against_the_event_only()
    {
        StartApp(WithWorkerKey);
        World.Publish("ct24", "Povodně", 0, 8);
        await using var worker = ConnectWorker(r => r.MaxSearches > 0 ? Failed(WorkerFailureKind.Error) : Scored(r));
        await _app.Pipeline.CollectAsync(Ct);

        await _app.Pipeline.ReviewAsync(Ct);

        Assert.Equal(1, Assert.Single(await ClustersAsync()).ReviewFailures);
        Assert.Equal(["review-local 1", "triage-local 1"], await UsageAsync());

        for (var i = 0; i < 3; i++) await _app.Pipeline.ReviewAsync(Ct);

        Assert.Equal(3, worker.Requests.Count(r => r.MaxSearches > 0));
        AssertNoApiCall();
        AssertNoAlert();
    }

    [Fact]
    public async Task Review_refused_by_the_worker_is_not_blamed_on_the_event()
    {
        StartApp(WithWorkerKey, WithoutFallback);
        World.Publish("ct24", "Povodně", 0, 8);
        await using var worker = ConnectWorker(r => r.MaxSearches > 0 ? Failed(WorkerFailureKind.Limit) : Scored(r));
        await _app.Pipeline.CollectAsync(Ct);

        await _app.Pipeline.ReviewAsync(Ct);

        Assert.Equal(1, worker.Requests.Count(r => r.MaxSearches > 0));
        Assert.Equal(0, Assert.Single(await ClustersAsync()).ReviewFailures);
        Assert.Equal(["triage-local 1"], await UsageAsync());
        AssertNoApiCall();
        AssertNoAlert();
    }

    [Fact]
    public async Task Refused_article_in_a_batch_is_not_blamed()
    {
        StartApp(WithWorkerKey, WithoutFallback);
        World.Publish("ct24", "Povodně", 0);
        World.Publish("novinky", "Volby", 1.5);
        Hub.Touch();

        var collecting = _app.Pipeline.CollectAsync(Ct);
        // A limit releases everything unclaimed, so both have to be claimed before the first answer.
        var (first, second) = await ClaimTwoAsync();
        Assert.True(Hub.Complete(first.Id, Scored(first.Request)));
        Assert.True(Hub.Complete(second.Id, Failed(WorkerFailureKind.Limit)));
        await collecting;

        var articles = await ArticlesAsync();
        Assert.Single(articles, a => a.Status == ArticleStatus.Triaged);
        var refused = Assert.Single(articles, a => a.Status == ArticleStatus.Clustered);
        Assert.Equal((0, null), (refused.Attempts, refused.LastError));
        AssertNoApiCall();
        AssertNoAlert();
    }

    [Theory]
    [InlineData(WorkerFailureKind.Limit, false)]
    [InlineData(WorkerFailureKind.Error, true)]
    public async Task Article_is_blamed_only_when_the_worker_tried_it(WorkerFailureKind kind, bool isBlamed)
    {
        StartApp(WithWorkerKey, WithoutFallback);
        World.Publish("ct24", "Povodně", 0);
        await using var worker = ConnectWorker(_ => Failed(kind));

        await _app.Pipeline.CollectAsync(Ct);

        var article = Assert.Single(await ArticlesAsync());
        Assert.Equal(ArticleStatus.Clustered, article.Status);
        Assert.Equal(isBlamed, article.Attempts > 0);
        Assert.Equal(isBlamed ? [$"triage-local {article.Attempts}"] : [], await UsageAsync());
        AssertNoApiCall();
        AssertNoAlert();
    }

    [Theory]
    [InlineData(13, false, 1)]
    [InlineData(11, false, 0)]
    [InlineData(13, true, 0)]
    public async Task Long_wait_without_a_worker_is_reported_once_per_run(int hours, bool hasFallback, int expected)
    {
        StartApp(WithWorkerKey, ("Pipeline:ApiFallback", hasFallback ? "true" : "false"));
        World.Publish("ct24", "Povodně", 0);
        World.Publish("novinky", "Volby", 1.5);
        // With fallback on, the articles wait because the API is down.
        World.IsLlmDown = true;
        await _app.Pipeline.CollectAsync(Ct);
        World.Now = World.Now.AddHours(hours);

        await _app.Pipeline.CollectAsync(Ct);

        Assert.All(await ArticlesAsync(), a => Assert.Equal(ArticleStatus.Clustered, a.Status));
        Assert.Equal(expected, _app.Logs.Count(l => l is { Level: LogLevel.Warning, Event: "WorkerMissing" }));
    }

    private async Task<(WorkerJob First, WorkerJob Second)> ClaimTwoAsync()
    {
        var first = Assert.Single(await Hub.ClaimAsync(1, ClaimWait, Ct));
        var second = Assert.Single(await Hub.ClaimAsync(1, ClaimWait, Ct));
        return (first, second);
    }

    /// <summary>Claims and answers in the background until disposed. Connected as soon as it is created.</summary>
    private sealed class FakeWorker : IAsyncDisposable
    {
        private const int Capacity = 4;

        private readonly ConcurrentQueue<LlmRequest> _requests = new();
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _loop;

        public FakeWorker(WorkerHub hub, Func<LlmRequest, WorkerResult> answer)
        {
            hub.Touch();
            _loop = RunAsync(hub, answer);
        }

        public IReadOnlyCollection<LlmRequest> Requests => _requests;

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            await _loop;
            _stop.Dispose();
        }

        private async Task RunAsync(WorkerHub hub, Func<LlmRequest, WorkerResult> answer)
        {
            try
            {
                while (true)
                {
                    foreach (var job in await hub.ClaimAsync(Capacity, ClaimWait, _stop.Token))
                    {
                        _requests.Enqueue(job.Request);
                        hub.Complete(job.Id, answer(job.Request));
                    }
                }
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested)
            {
                // Disconnected by the test.
            }
        }
    }
}
