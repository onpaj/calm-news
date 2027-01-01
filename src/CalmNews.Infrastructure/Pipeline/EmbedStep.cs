using CalmNews.Core.Llm;
using CalmNews.Infrastructure.Data;
using CalmNews.Infrastructure.Llm;
using Microsoft.EntityFrameworkCore;
using Pgvector;

namespace CalmNews.Infrastructure.Pipeline;

public class EmbedStep(CalmDbContext db, EmbeddingClient client, UsageLog usage)
{
    public async Task RunAsync(CancellationToken ct)
    {
        while (true)
        {
            var batch = await db.Articles.Where(a => a.Status == ArticleStatus.New)
                .OrderBy(a => a.PublishedAt).Take(EmbeddingClient.MaxBatchSize).ToListAsync(ct);
            if (batch.Count == 0) return;

            var result = await client.EmbedAsync([.. batch.Select(a => a.Title + "\n" + a.Perex)], ct);
            await usage.AddAsync(Stages.Embedding, EmbeddingClient.Model, new LlmUsage(result.Tokens, 0, 0), ct);
            foreach (var (article, vector) in batch.Zip(result.Vectors))
            {
                article.Embedding = new Vector(vector);
                article.Status = ArticleStatus.Embedded;
            }

            await db.SaveChangesAsync(ct);
        }
    }
}
