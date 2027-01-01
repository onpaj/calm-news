using CalmNews.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CalmNews.Infrastructure.Pipeline;

public class RetentionStep(CalmDbContext db, TimeProvider time, IOptions<PipelineOptions> options)
{
    public async Task RunAsync(CancellationToken ct)
    {
        var limit = time.GetUtcNow().AddDays(-options.Value.RetentionDays);
        // By the event, not the article: a story that is still running keeps its beginning.
        await db.Articles.Where(a => a.Cluster != null ? a.Cluster.LastArticleAt < limit : a.PublishedAt < limit).ExecuteDeleteAsync(ct);
        await db.Clusters.Where(c => c.LastArticleAt < limit).ExecuteDeleteAsync(ct);
        await db.Digests.Where(d => d.CreatedAt < limit).ExecuteDeleteAsync(ct);
        await db.Database.ExecuteSqlRawAsync(
            "VACUUM (ANALYZE) articles, article_scores, article_keywords, clusters, cluster_reviews, digests, event_reads", ct);
    }
}
