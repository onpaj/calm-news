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
        await using var app = new TestApp(postgres, new Dictionary<string, string>
        {
            ["Worker:Key"] = WorkerKey,
            ["Pipeline:ApiFallback"] = "false",
        });
        app.World.Publish("ct24", "Povodně", 0, 8);
        using var http = app.CreateClient();
        http.DefaultRequestHeaders.Add("X-Worker-Key", WorkerKey);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var loop = new WorkerLoop(new ServerClient(http), new WorldRunner(app.World), 4, TimeProvider.System, _ => { }).RunAsync(stop.Token);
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

    private sealed class WorldRunner(World world) : IClaudeRunner
    {
        public Task<WorkerResult> RunAsync(LlmRequest request, CancellationToken ct) =>
            Task.FromResult(new WorkerResult(world.Answer(request)));
    }
}
