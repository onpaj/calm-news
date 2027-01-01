using CalmNews.Core.Clustering;
using CalmNews.Core.Triage;
using CalmNews.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Pgvector;

namespace CalmNews.Infrastructure.Pipeline;

/// <summary>Keeps the totals stored on an event in step with its articles.</summary>
public class ClusterStore(CalmDbContext db, TimeProvider time)
{
    public async Task<Cluster> CreateAsync(ArticleEntity article, CancellationToken ct)
    {
        var cluster = new Cluster { FirstSeenAt = article.PublishedAt, LastArticleAt = article.PublishedAt, UpdatedAt = time.GetUtcNow() };
        db.Clusters.Add(cluster);
        await db.SaveChangesAsync(ct);
        return cluster;
    }

    /// <summary>Recalculates the event from its saved articles; an event left without any is removed.</summary>
    public async Task RefreshAsync(long clusterId, CancellationToken ct)
    {
        await db.SaveChangesAsync(ct);
        var cluster = await db.Clusters.SingleOrDefaultAsync(c => c.Id == clusterId, ct);
        if (cluster is null) return;

        var articles = await db.Articles.Include(a => a.Source).Include(a => a.Score)
            .Where(a => a.ClusterId == clusterId).OrderBy(a => a.PublishedAt).ToListAsync(ct);
        if (articles.Count == 0)
        {
            db.Clusters.Remove(cluster);
            await db.SaveChangesAsync(ct);
            return;
        }

        cluster.FirstSeenAt = articles[0].PublishedAt;
        cluster.LastArticleAt = articles[^1].PublishedAt;
        cluster.UpdatedAt = time.GetUtcNow();
        cluster.ArticleCount = articles.Count;
        cluster.Centroid = Centroid([.. articles.Where(a => a.Embedding is not null).Select(a => a.Embedding!.ToArray())]);

        var aggregate = EventAggregate.Calculate(
            [.. articles.Select(a => new EventMember(a.Source.Name, a.Source.Weight, a.ContentHash, a.Score?.Value))]);
        cluster.Significance = aggregate?.Significance;
        cluster.SourceCount = aggregate?.SourceCount ?? 1;
        if (aggregate is not null)
        {
            cluster.Sensationalism = aggregate.Sensationalism;
            cluster.Negativity = aggregate.Negativity;
            cluster.Categories = aggregate.Categories.ToDictionary();
            // A review has better texts than a single article.
            if (cluster.ReviewCount == 0) SetTexts(cluster, articles);
        }

        await db.SaveChangesAsync(ct);
    }

    private static void SetTexts(Cluster cluster, IEnumerable<ArticleEntity> articles)
    {
        TriageScore best = articles.Where(a => a.Score is not null)
            .OrderByDescending(a => a.Source.Weight).ThenByDescending(a => a.Score!.Value.Significance).ThenBy(a => a.Id)
            .First().Score!.Value;
        cluster.NeutralTitle = best.NeutralTitle;
        cluster.Summary = best.OneLineSummary;
    }

    private static Vector? Centroid(IReadOnlyList<float[]> vectors) => vectors.Count == 0
        ? null
        : new Vector(Enumerable.Range(0, vectors[0].Length).Select(i => vectors.Average(v => v[i])).ToArray());
}
