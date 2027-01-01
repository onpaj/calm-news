using CalmNews.Core.Articles;
using CalmNews.Core.Review;
using CalmNews.Core.Llm;
using CalmNews.Infrastructure.Data;
using CalmNews.Infrastructure.Feeds;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CalmNews.Infrastructure.Pipeline;

public class ReviewStep(
    CalmDbContext db, LlmRouter router, IFullTextClient texts, UsageLog usage, TimeProvider time,
    IOptions<PipelineOptions> options, ILogger<ReviewStep> logger)
{
    // An event that keeps failing must not eat the budget of the others.
    private const int MaxFailures = 3;
    private const double WarnShare = 0.8;

    // An older event will not get into a digest any more.
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);
    private readonly PipelineOptions _options = options.Value;

    public async Task RunAsync(CancellationToken ct)
    {
        var hasApiFailed = false;
        foreach (var id in await DueAsync(ct))
        {
            var lane = await router.OpenAsync(Stages.Review, wanted: 1, ct);
            if (lane.Client is null)
            {
                if (!lane.IsBudgetSpent) logger.LogInformation("Reviews wait for the local worker");
                return;
            }

            var outcome = await ReviewAsync(new Reviewer(lane.Client, _options.Review), id, ct);
            if (outcome is { IsFree: false, IsLocal: false }) await WarnNearLimitAsync(ct);

            // One failure may be the event's own; two in a row mean the API is down.
            if (outcome.IsApiFailure && hasApiFailed) return;
            hasApiFailed = outcome.IsApiFailure;
        }
    }

    /// <summary>Called after every paid review, so the share is passed exactly once a day.</summary>
    private async Task WarnNearLimitAsync(CancellationToken ct)
    {
        var spent = await usage.CallsTodayAsync(Stages.Review, ct);
        if (spent == (int)Math.Ceiling(_options.MaxReviewsPerDay * WarnShare))
        {
            logger.LogWarning(PipelineEvents.BudgetNearlySpent, "Used {Spent} of {Limit} reviews today", spent, _options.MaxReviewsPerDay);
        }
    }

    private async Task<IReadOnlyList<long>> DueAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var since = now - MaxAge;
        var events = await db.Clusters.AsNoTracking()
            .Where(c => c.LastArticleAt >= since && c.Significance >= ReviewRules.MinSignificance && c.ReviewFailures < MaxFailures)
            .OrderByDescending(c => c.Significance).ThenByDescending(c => c.SourceCount)
            .ToListAsync(ct);
        return [.. events.Where(c => ReviewRules.IsDue(new ReviewCandidate(
            c.Significance!.Value, c.SourceCount, c.ReviewCount, c.Verdict, c.SourceCountAtReview, c.ReviewedAt), now)).Select(c => c.Id)];
    }

    private async Task<LlmOutcome<EventReview>> ReviewAsync(Reviewer reviewer, long clusterId, CancellationToken ct)
    {
        var cluster = await db.Clusters.SingleAsync(c => c.Id == clusterId, ct);
        var entities = await db.Articles.AsNoTracking().Include(a => a.Source).Where(a => a.ClusterId == clusterId)
            .OrderByDescending(a => a.Source.Weight).ThenBy(a => a.PublishedAt).ToListAsync(ct);
        Article[] articles = [.. entities.Select(TriageStep.ToArticle)];

        var outcome = await reviewer.ReviewAsync(articles, await texts.FetchForEventAsync(articles, ct), ct);
        if (outcome.IsFree)
        {
            // Says nothing about the event and costs nothing, so the next run simply tries again.
            if (outcome.IsRefusedByWorker) logger.LogInformation("Review was not done by the local worker: {Error}", outcome.Error);
            else logger.LogError(PipelineEvents.StepFailed, "Review API is failing: {Error}", outcome.Error);
            return outcome;
        }

        await router.RecordAsync(Stages.Review, _options.ReviewModel, outcome, ct);
        if (outcome.Value is { } review) Apply(cluster, review, outcome.Usage);
        else
        {
            cluster.ReviewFailures++;
            logger.LogWarning("Review of event {Id} failed: {Error}", clusterId, outcome.Error);
        }

        await db.SaveChangesAsync(ct);
        return outcome;
    }

    private void Apply(Cluster cluster, EventReview review, LlmUsage spent)
    {
        var now = time.GetUtcNow();
        db.ClusterReviews.Add(new ClusterReview
        {
            ClusterId = cluster.Id,
            Value = review,
            Model = _options.ReviewModel,
            PromptVersion = ReviewPrompt.Version,
            CreatedAt = now,
            InputTokens = spent.InputTokens,
            OutputTokens = spent.OutputTokens,
            SearchCount = spent.Searches,
        });
        (cluster.NeutralTitle, cluster.Summary, cluster.Verdict) = (review.NeutralTitle, review.Summary, review.Verdict);
        (cluster.ReviewedAt, cluster.SourceCountAtReview, cluster.ReviewFailures) = (now, cluster.SourceCount, 0);
        cluster.ReviewCount++;
    }
}
