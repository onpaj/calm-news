using CalmNews.Core.Llm;
using CalmNews.Infrastructure.Data;
using CalmNews.Infrastructure.Llm;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CalmNews.Infrastructure.Pipeline;

public class WorkerStatsQuery(CalmDbContext db, WorkerHub hub, TimeProvider time, IOptions<PipelineOptions> options)
{
    private readonly PipelineOptions _options = options.Value;

    public async Task<WorkerStats> RunAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var status = hub.Status;
        var load = hub.Load;
        var articles = await db.Articles.GroupBy(a => a.Status).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        var dueReviews = await DueReviews.FindAsync(db, now, ct);
        var queue = new QueueStats(
            articles.GetValueOrDefault(ArticleStatus.Clustered),
            articles.GetValueOrDefault(ArticleStatus.New) + articles.GetValueOrDefault(ArticleStatus.Embedded),
            dueReviews.Count, load.Unclaimed, load.Running);
        // Not IsAvailable: a worker in a cool-down is still connected.
        return new WorkerStats(
            now, status.IsConnected, status.CoolDownUntil, _options.ApiFallback, load.LastMinute, queue, await TodayAsync(now, ct));
    }

    private async Task<IReadOnlyList<StageStats>> TodayAsync(DateTimeOffset now, CancellationToken ct)
    {
        var day = DateOnly.FromDateTime(now.UtcDateTime);
        var used = (await db.LlmUsage.AsNoTracking().Where(u => u.Day == day).ToListAsync(ct)).ToLookup(u => u.Stage);
        return
        [
            Sum(Stages.LocalTriage, _options.MaxLocalTriagesPerDay, isLocal: true),
            Sum(Stages.LocalReview, _options.MaxLocalReviewsPerDay, isLocal: true),
            Sum(Stages.Triage, _options.MaxTriagesPerDay, isLocal: false),
            Sum(Stages.Review, _options.MaxReviewsPerDay, isLocal: false),
            Sum(Stages.Embedding, maxCalls: null, isLocal: false),
        ];

        StageStats Sum(string stage, int? maxCalls, bool isLocal)
        {
            var models = used[stage].Select(u => (u.Model, u.Calls, Usage: new LlmUsage(u.InputTokens, u.OutputTokens, u.Searches))).ToList();
            var costs = models.Select(m => ModelPricing.CostUsd(m.Model, m.Usage)).ToList();
            return new StageStats(
                stage, models.Sum(m => m.Calls), maxCalls, models.Aggregate(LlmUsage.Zero, (sum, m) => sum + m.Usage),
                costs.Contains(null) ? null : costs.Sum(), isLocal);
        }
    }
}
