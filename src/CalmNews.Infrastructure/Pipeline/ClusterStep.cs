using CalmNews.Core.Clustering;
using CalmNews.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Pgvector.EntityFrameworkCore;

namespace CalmNews.Infrastructure.Pipeline;

public class ClusterStep(CalmDbContext db, ClusterStore clusters, IOptions<PipelineOptions> options)
{
    private const int Neighbours = 5;
    private const int MaxCandidates = 3;

    /// <returns>How many articles moved on. Some may have to wait for triage to place their neighbour first.</returns>
    public async Task<int> RunAsync(CancellationToken ct)
    {
        var waiting = await db.Articles.Where(a => a.Status == ArticleStatus.Embedded)
            .OrderBy(a => a.PublishedAt).ThenBy(a => a.Id).ToListAsync(ct);
        var placed = 0;
        foreach (var article in waiting)
        {
            if (!await PlaceAsync(article, ct)) continue;
            article.Status = ArticleStatus.Clustered;
            await db.SaveChangesAsync(ct);
            placed++;
        }

        return placed;
    }

    private async Task<bool> PlaceAsync(ArticleEntity article, CancellationToken ct)
    {
        var (from, to) = (article.PublishedAt - Similarity.Window, article.PublishedAt + Similarity.Window);
        var vector = article.Embedding!;
        // Only articles that already belong to an event or are about to; roundups have none for good.
        var nearest = await db.Articles
            .Where(a => a.Id != article.Id && a.Embedding != null && a.PublishedAt >= from && a.PublishedAt <= to
                && (a.ClusterId != null || a.Status == ArticleStatus.Clustered))
            .OrderBy(a => a.Embedding!.CosineDistance(vector))
            .Take(Neighbours)
            .Select(a => new { a.ClusterId, Similarity = 1 - a.Embedding!.CosineDistance(vector) })
            .ToListAsync(ct);

        if (nearest.Count > 0 && nearest[0].Similarity >= options.Value.HighThreshold)
        {
            // The neighbour itself waits for triage. Deciding now would start a second event about the same thing.
            if (nearest[0].ClusterId is not { } clusterId) return false;
            article.ClusterId = clusterId;
            await clusters.RefreshAsync(clusterId, ct);
            return true;
        }

        article.CandidateClusterIds = [.. nearest
            .Where(n => n.Similarity >= options.Value.LowThreshold && n.ClusterId is not null)
            .Select(n => n.ClusterId!.Value).Distinct().Take(MaxCandidates)];
        if (article.CandidateClusterIds.Length > 0) return true;

        var cluster = await clusters.CreateAsync(article, ct);
        article.ClusterId = cluster.Id;
        await clusters.RefreshAsync(cluster.Id, ct);
        return true;
    }
}
