using CalmNews.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CalmNews.Infrastructure.Pipeline;

/// <summary>
/// Runs the steps. They communicate only through article states in the database, so a failed step is logged,
/// the following ones work on what is ready, and the next run picks up the rest.
/// </summary>
public class PipelineRunner(
    IServiceScopeFactory scopes, TimeProvider time, IOptions<PipelineOptions> options, ILogger<PipelineRunner> logger)
{
    private const int MaxRounds = 10;
    private const long LockKey = 0x63616C6D;
    private static readonly TimeSpan SilenceLimit = TimeSpan.FromHours(2);

    public Task CollectAsync(CancellationToken ct) => LockedAsync(async () =>
    {
        await StepAsync<IngestStep>((step, c) => step.RunAsync(c), ct);
        await StepAsync<EmbedStep>((step, c) => step.RunAsync(c), ct);
        await PlaceAndScoreAsync(ct);
        await StepAsync<MergeStep>((step, c) => step.RunAsync(c), ct);
        await CheckSilenceAsync(ct);
        await CheckWaitingAsync(ct);
    }, ct);

    public Task ReviewAsync(CancellationToken ct) => LockedAsync(() => StepAsync<ReviewStep>((step, c) => step.RunAsync(c), ct), ct);

    public Task DigestAsync(CancellationToken ct) => LockedAsync(() => StepAsync<DigestStep>((step, c) => step.RunAsync(c), ct), ct);

    public Task RetentionAsync(CancellationToken ct) => LockedAsync(() => StepAsync<RetentionStep>((step, c) => step.RunAsync(c), ct), ct);

    /// <summary>An article can depend on its neighbour being triaged first, so the two steps take turns.</summary>
    private async Task PlaceAndScoreAsync(CancellationToken ct)
    {
        for (var round = 0; round < MaxRounds; round++)
        {
            var moved = 0;
            await StepAsync<ClusterStep>(async (step, c) => moved += await step.RunAsync(c), ct);
            await StepAsync<TriageStep>(async (step, c) => moved += await step.RunAsync(c), ct);
            if (moved == 0) return;
        }
    }

    private async Task StepAsync<T>(Func<T, CancellationToken, Task> run, CancellationToken ct) where T : notnull
    {
        // A scope of its own: after a failed save the database context cannot be trusted.
        await using var scope = scopes.CreateAsyncScope();
        try
        {
            await run(scope.ServiceProvider.GetRequiredService<T>(), ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(PipelineEvents.StepFailed, e, "Step {Step} failed", typeof(T).Name);
        }
    }

    private async Task CheckSilenceAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var last = await scope.ServiceProvider.GetRequiredService<CalmDbContext>().Articles.MaxAsync(a => (DateTimeOffset?)a.FetchedAt, ct);
        if (last is null || time.GetUtcNow() - last > SilenceLimit)
        {
            logger.LogWarning(PipelineEvents.NoNewArticles, "No new article since {Last}", last);
        }
    }

    /// <summary>
    /// Without the fallback, work waits for the worker in silence, so a forgotten worker has to show up somewhere.
    /// Only articles are measured: reviews also wait for ordinary reasons.
    /// </summary>
    private async Task CheckWaitingAsync(CancellationToken ct)
    {
        if (options.Value.ApiFallback) return;
        await using var scope = scopes.CreateAsyncScope();
        var oldest = await scope.ServiceProvider.GetRequiredService<CalmDbContext>().Articles
            .Where(a => a.Status == ArticleStatus.Clustered).MinAsync(a => (DateTimeOffset?)a.FetchedAt, ct);
        if (time.GetUtcNow() - oldest > TimeSpan.FromHours(options.Value.MaxWaitHours))
        {
            logger.LogWarning(PipelineEvents.WorkerMissing, "Articles have been waiting for the local worker since {Oldest}", oldest);
        }
    }

    /// <summary>
    /// One job at a time, even while a deployment briefly runs the old and the new version side by side.
    /// The lock belongs to the connection, so a crash releases it.
    /// </summary>
    private async Task LockedAsync(Func<Task> run, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<CalmDbContext>().Database;
        await database.OpenConnectionAsync(ct);
        var isLocked = (await database.SqlQuery<bool>($"SELECT pg_try_advisory_lock({LockKey}) AS \"Value\"").ToListAsync(ct))[0];
        if (!isLocked)
        {
            logger.LogInformation("Another job is running, skipping this one");
            return;
        }

        try
        {
            await run();
        }
        finally
        {
            await database.ExecuteSqlAsync($"SELECT pg_advisory_unlock({LockKey})", CancellationToken.None);
        }
    }
}
