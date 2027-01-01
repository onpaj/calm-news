using CalmNews.Core.Clustering;
using CalmNews.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CalmNews.Infrastructure.Pipeline;

/// <summary>Joins events that turned out to be the same one, typically when the first articles came out together.</summary>
public class MergeStep(
    CalmDbContext db, ClusterStore clusters, TimeProvider time, IOptions<PipelineOptions> options, ILogger<MergeStep> logger)
{
    private static readonly TimeSpan RecentChange = TimeSpan.FromHours(1);

    private sealed record Item(long Id, DateTimeOffset First, DateTimeOffset Last, DateTimeOffset Updated, float[] Centroid);

    public async Task RunAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var since = now - Similarity.Window;
        var items = (await db.Clusters.Where(c => c.LastArticleAt >= since && c.Centroid != null)
                .Select(c => new { c.Id, c.FirstSeenAt, c.LastArticleAt, c.UpdatedAt, c.Centroid }).ToListAsync(ct))
            .Select(c => new Item(c.Id, c.FirstSeenAt, c.LastArticleAt, c.UpdatedAt, c.Centroid!.ToArray()))
            .OrderBy(c => c.Id).ToList();

        var gone = new HashSet<long>();
        foreach (var changed in items.Where(i => now - i.Updated <= RecentChange))
        {
            if (gone.Contains(changed.Id)) continue;
            var twin = items.Where(other => other.Id != changed.Id && !gone.Contains(other.Id) && Overlap(changed, other))
                .Select(other => (other.Id, Score: Similarity.Cosine(changed.Centroid, other.Centroid)))
                .Where(x => x.Score >= options.Value.HighThreshold)
                .OrderByDescending(x => x.Score).FirstOrDefault();
            if (twin.Id == 0) continue;

            var (keep, drop) = (Math.Min(changed.Id, twin.Id), Math.Max(changed.Id, twin.Id));
            await MergeAsync(keep, drop, ct);
            // Both are done for this run: the kept one has a new centre that has not been compared yet.
            gone.UnionWith([keep, drop]);
            logger.LogInformation("Merged event {Dropped} into {Kept}, similarity {Similarity:0.00}", drop, keep, twin.Score);
        }
    }

    private static bool Overlap(Item a, Item b) =>
        a.First <= b.Last + Similarity.Window && b.First <= a.Last + Similarity.Window;

    private async Task MergeAsync(long keep, long drop, CancellationToken ct)
    {
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            var (target, source) = (await db.Clusters.SingleAsync(c => c.Id == keep, ct), await db.Clusters.SingleAsync(c => c.Id == drop, ct));
            await db.Articles.Where(a => a.ClusterId == drop).ExecuteUpdateAsync(s => s.SetProperty(a => a.ClusterId, keep), ct);
            await db.ClusterReviews.Where(r => r.ClusterId == drop).ExecuteUpdateAsync(s => s.SetProperty(r => r.ClusterId, keep), ct);
            // Digests remember what a reader has already seen, so they have to follow the merge.
            await db.Database.ExecuteSqlAsync(
                $"UPDATE digests SET cluster_ids = array_replace(cluster_ids, {drop}, {keep}) WHERE {drop} = ANY(cluster_ids)", ct);
            TakeOverReview(target, source);
            db.Clusters.Remove(source);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        // Bulk updates go around the change tracker, which would otherwise return stale articles.
        db.ChangeTracker.Clear();
        await clusters.RefreshAsync(keep, ct);
    }

    private static void TakeOverReview(Cluster target, Cluster source)
    {
        target.ReviewCount += source.ReviewCount;
        if (source.ReviewedAt is null || source.ReviewedAt <= target.ReviewedAt) return;
        (target.ReviewedAt, target.Verdict, target.SourceCountAtReview) = (source.ReviewedAt, source.Verdict, source.SourceCountAtReview);
        (target.NeutralTitle, target.Summary) = (source.NeutralTitle, source.Summary);
    }
}
