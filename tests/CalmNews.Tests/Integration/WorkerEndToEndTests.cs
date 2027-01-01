using CalmNews.Core.Llm;
using CalmNews.Infrastructure.Data;
using CalmNews.Infrastructure.Llm;
using CalmNews.Worker;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CalmNews.Tests.Integration;

public sealed class WorkerEndToEndTests(Postgres postgres)
{
    private const string WorkerKey = "test-worker-key";

    // Nothing waits this long unless the test is about to fail.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Worker_scores_and_reviews_through_the_real_endpoints()
    {
        await using var app = NewApp();
        app.World.Publish("ct24", "Povodně", 0, 8);
        using var http = app.CreateClient();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var loop = Start(app, http, concurrency: 4, stop.Token);
        await ConnectedAsync(app, loop);

        await app.Pipeline.CollectAsync(Ct);
        await app.Pipeline.ReviewAsync(Ct);
        await stop.CancelAsync();
        await loop.WaitAsync(Patience, Ct);

        Assert.Equal(ArticleStatus.Triaged, (await app.QueryAsync(db => db.Articles.SingleAsync(Ct))).Status);
        Assert.NotNull((await app.QueryAsync(db => db.Clusters.SingleAsync(Ct))).ReviewedAt);
        Assert.Equal(["review-local", "triage-local"], await app.QueryAsync(db =>
            db.LlmUsage.Where(u => u.Stage != "embedding").Select(u => u.Stage).Order().ToListAsync(Ct)));
    }

    [Fact]
    public async Task Stopping_worker_releases_a_job_it_never_received()
    {
        await using var app = NewApp();
        app.World.Publish("ct24", "Povodně", 0, at: app.World.Now.AddHours(-2));
        app.World.Publish("ct24", "Volby", 1.5, at: app.World.Now.AddHours(-1));
        var connection = new LosingConnection("Volby");
        using var http = app.CreateDefaultClient(connection);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        // One at a time, so that the older article is finished before the other one gets lost.
        var loop = Start(app, http, concurrency: 1, stop.Token);
        await ConnectedAsync(app, loop);

        var collecting = app.Pipeline.CollectAsync(Ct);
        await connection.Lost.WaitAsync(Patience, Ct);
        await stop.CancelAsync();
        await loop.WaitAsync(Patience, Ct);
        await collecting.WaitAsync(Patience, Ct);

        var articles = await app.QueryAsync(db => db.Articles.AsNoTracking().OrderBy(a => a.PublishedAt).ToListAsync(Ct));
        Assert.Equal([(ArticleStatus.Triaged, 0), (ArticleStatus.Clustered, 0)], articles.Select(a => (a.Status, a.Attempts)));
    }

    private TestApp NewApp() => new(postgres, new Dictionary<string, string>
    {
        ["Worker:Key"] = WorkerKey,
        ["Pipeline:ApiFallback"] = "false",
    });

    private static Task Start(TestApp app, HttpClient http, int concurrency, CancellationToken ct)
    {
        http.DefaultRequestHeaders.Add("X-Worker-Key", WorkerKey);
        return new WorkerLoop(new ServerClient(http), new WorldRunner(app.World), concurrency, TimeProvider.System, _ => { }).RunAsync(ct);
    }

    private static async Task ConnectedAsync(TestApp app, Task loop)
    {
        var hub = app.Services.GetRequiredService<WorkerHub>();
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        patience.CancelAfter(Patience);
        while (!hub.IsAvailable)
        {
            if (loop.IsCompleted) await loop;
            await Task.Delay(10, patience.Token);
        }
    }

    /// <summary>The server hands out the job with this title, but its answer never arrives.</summary>
    private sealed class LosingConnection(string title) : DelegatingHandler
    {
        private readonly TaskCompletionSource _lost = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Lost => _lost.Task;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var response = await base.SendAsync(request, ct);
            if ((await response.Content.ReadAsStringAsync(ct)).Contains(title, StringComparison.Ordinal))
            {
                response.Dispose();
                _lost.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
            }

            return response;
        }
    }

    private sealed class WorldRunner(World world) : IClaudeRunner
    {
        public Task<WorkerResult> RunAsync(LlmRequest request, CancellationToken ct) =>
            Task.FromResult(new WorkerResult(world.Answer(request)));
    }
}
