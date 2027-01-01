using CalmNews.Core.Articles;
using CalmNews.Core.Llm;
using CalmNews.Core.Triage;
using CalmNews.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CalmNews.Infrastructure.Pipeline;

public class TriageStep(
    CalmDbContext db, LlmRouter router, ClusterStore clusters, TimeProvider time,
    IOptions<PipelineOptions> options, ILogger<TriageStep> logger)
{
    private const int BatchSize = 8;

    // Failures of the API count only when it scores other articles, so an outage uses none of them up.
    // The worker tells its own trouble from a failed article, so its failures always count.
    private const int MaxAttempts = 10;
    private readonly PipelineOptions _options = options.Value;

    /// <returns>How many articles were finished, successfully or not.</returns>
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var finished = 0;
        var refused = new HashSet<long>();
        while (true)
        {
            var lane = await router.OpenAsync(Stages.Triage, BatchSize, ct);
            if (lane.Client is null)
            {
                LogClosed(lane);
                return finished;
            }

            var batch = await db.Articles.Include(a => a.Source).Where(a => a.Status == ArticleStatus.Clustered && !refused.Contains(a.Id))
                .OrderBy(a => a.PublishedAt).ThenBy(a => a.Id).Take(lane.Calls).ToListAsync(ct);
            if (batch.Count == 0) return finished;

            var triager = new Triager(lane.Client, _options.Triage);
            var candidates = await CandidatesAsync(batch, ct);
            var outcomes = await Task.WhenAll(batch.Select(a => triager.TriageAsync(ToArticle(a), candidates[a.Id], ct)));

            // Judged without the worker's outcomes: its success must not make the articles look guilty of an outage.
            var isApiDown = outcomes.Any(o => !o.IsLocal) && outcomes.All(o => o.IsLocal || o.IsApiFailure);
            var isWorkerFailing = outcomes.All(o => o.IsLocal && o.IsApiFailure);
            if (isApiDown) logger.LogError(PipelineEvents.StepFailed, "Triage API is failing: {Error}", outcomes.First(o => !o.IsLocal).Error);
            if (isWorkerFailing) logger.LogWarning("Triage by the local worker is failing: {Error}", outcomes[0].Error);

            // Saved one by one: the calls are paid for, so none of them may be lost to a problem with another.
            foreach (var (article, outcome) in batch.Zip(outcomes))
            {
                await router.RecordAsync(Stages.Triage, _options.TriageModel, outcome, ct);

                // Nobody could do the work, which says nothing about the article: it waits for the next run.
                if (outcome.IsRefusedByWorker || (isApiDown && !outcome.IsLocal))
                {
                    refused.Add(article.Id);
                    continue;
                }

                // Together or not at all: a half-saved article would belong to no event and nothing would pick it up again.
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                if (await ApplyAsync(article, outcome, ct)) finished++;
                else refused.Add(article.Id);
                await transaction.CommitAsync(ct);
            }

            if (isApiDown || isWorkerFailing) return finished;
        }
    }

    public static Article ToArticle(ArticleEntity a) =>
        new(a.UrlCanonical, a.Source.Name, a.Title, a.Perex, a.PublishedAt, a.RssCategories);

    private void LogClosed(LlmLane lane)
    {
        if (lane.IsBudgetSpent) logger.LogWarning(PipelineEvents.BudgetNearlySpent, "Daily triage limit {Limit} reached", _options.MaxTriagesPerDay);
        else logger.LogInformation("Triage waits for the local worker");
    }

    private async Task<Dictionary<long, IReadOnlyList<ClusterCandidate>>> CandidatesAsync(
        IReadOnlyList<ArticleEntity> batch, CancellationToken ct)
    {
        long[] ids = [.. batch.SelectMany(a => a.CandidateClusterIds).Distinct()];
        var events = await db.Clusters.Where(c => ids.Contains(c.Id) && c.Articles.Any())
            .Select(c => new
            {
                c.Id,
                c.LastArticleAt,
                c.NeutralTitle,
                OriginalTitle = c.Articles.OrderBy(a => a.Id).First().Title,
            })
            .ToDictionaryAsync(c => c.Id, c => new ClusterCandidate(
                c.Id, c.NeutralTitle.Length > 0 ? c.NeutralTitle : c.OriginalTitle, c.LastArticleAt), ct);
        return batch.ToDictionary(a => a.Id, a => (IReadOnlyList<ClusterCandidate>)
            [.. a.CandidateClusterIds.Where(events.ContainsKey).Select(id => events[id])]);
    }

    private async Task<bool> ApplyAsync(ArticleEntity article, LlmOutcome<TriageScore> outcome, CancellationToken ct)
    {
        if (outcome.Value is not { } score)
        {
            article.LastError = outcome.Error;
            article.Attempts++;
            if (outcome.IsApiFailure && article.Attempts < MaxAttempts)
            {
                await db.SaveChangesAsync(ct);
                return false;
            }

            logger.LogWarning("Triage of article {Id} failed: {Error}", article.Id, outcome.Error);
            article.Status = ArticleStatus.Failed;
            await PlaceAsync(article, article.ClusterId, ct);
            return true;
        }

        db.ArticleScores.Add(new ArticleScore
        {
            ArticleId = article.Id,
            Value = score,
            Model = _options.TriageModel,
            PromptVersion = TriagePrompt.Version,
            ScoredAt = time.GetUtcNow(),
        });
        db.ArticleKeywords.AddRange(score.Keywords
            .Where(k => !string.IsNullOrWhiteSpace(k.Text))
            .Select(k => new ArticleKeyword { ArticleId = article.Id, Keyword = k.Text.Trim().ToLowerInvariant(), Kind = k.Kind })
            .DistinctBy(k => k.Keyword));
        article.LastError = null;
        article.Status = ArticleStatus.Triaged;

        if (score.ContentType == ContentType.Roundup)
        {
            await RemoveFromEventAsync(article, ct);
            return true;
        }

        await PlaceAsync(article, article.ClusterId ?? score.ClusterChoice, ct);
        return true;
    }

    private async Task PlaceAsync(ArticleEntity article, long? clusterId, CancellationToken ct)
    {
        // The chosen event may have been removed since, for example with the only article it had.
        if (clusterId is null || !await db.Clusters.AnyAsync(c => c.Id == clusterId, ct))
        {
            clusterId = (await clusters.CreateAsync(article, ct)).Id;
        }

        article.ClusterId = clusterId;
        await clusters.RefreshAsync(clusterId.Value, ct);
    }

    /// <summary>A summary of unrelated events would glue them together, so it belongs to none.</summary>
    private async Task RemoveFromEventAsync(ArticleEntity article, CancellationToken ct)
    {
        var previous = article.ClusterId;
        article.ClusterId = null;
        await db.SaveChangesAsync(ct);
        if (previous is { } id) await clusters.RefreshAsync(id, ct);
    }
}
