using CalmNews.Core;
using CalmNews.Core.Articles;
using CalmNews.Infrastructure.Data;
using CalmNews.Infrastructure.Feeds;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CalmNews.Infrastructure.Pipeline;

public class IngestStep(
    CalmDbContext db, FeedClient client, TimeProvider time, IOptions<PipelineOptions> options, ILogger<IngestStep> logger)
{
    private const int MaxErrorsInRow = 5;
    private static readonly TimeSpan SkipAfterErrors = TimeSpan.FromHours(2);
    private static readonly TimeSpan ClockTolerance = TimeSpan.FromMinutes(5);

    public async Task RunAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var sources = await db.Sources.Where(s => s.Enabled && (s.SkipUntil == null || s.SkipUntil <= now)).ToListAsync(ct);
        var results = await Task.WhenAll(sources.Select(async source => (Source: source, Result: await client.FetchAsync(
            new FeedSource(source.Name, source.FeedUrl, source.Language, source.Weight), ct,
            new FeedVersion(source.Etag, source.LastModified)))));

        var added = 0;
        foreach (var (source, result) in results)
        {
            foreach (var article in result.Feed?.Articles ?? [])
            {
                if (article.PublishedAt < now.AddHours(-options.Value.MaxArticleAgeHours)) continue;
                added += await InsertAsync(source, article, now, ct);
            }

            // Only after its articles are stored: otherwise a crash would hide them behind "not modified".
            Record(source, result, now);
            await db.SaveChangesAsync(ct);
        }

        logger.LogInformation("Ingest: {Added} new articles from {Sources} sources", added, sources.Count);
    }

    private Task<int> InsertAsync(Source source, Article article, DateTimeOffset now, CancellationToken ct)
    {
        // A publisher's clock running ahead must not push the article in front of everything else.
        var published = (article.PublishedAt > now + ClockTolerance ? now : article.PublishedAt).ToUniversalTime();
        var hash = StableHash.Of(Normalize(article.Title) + "\n" + Normalize(article.Perex));
        string[] categories = [.. article.RssCategories];
        return db.Database.ExecuteSqlAsync($"""
            INSERT INTO articles (source_id, url_canonical, title, perex, rss_categories, published_at, fetched_at,
                                  image_url, content_hash, candidate_cluster_ids, status, attempts)
            VALUES ({source.Id}, {article.Url}, {article.Title}, {article.Perex}, {categories}, {published}, {now},
                    {article.ImageUrl}, {hash}, {Array.Empty<long>()}, {nameof(ArticleStatus.New)}, 0)
            ON CONFLICT DO NOTHING
            """, ct);
    }

    private void Record(Source source, FeedResult result, DateTimeOffset now)
    {
        source.LastFetchedAt = now;
        source.LastError = result.Error;
        source.ErrorsInRow = result.Error is null ? 0 : source.ErrorsInRow + 1;
        source.SkipUntil = null;
        (source.Etag, source.LastModified) = (result.Version.Etag, result.Version.LastModified);
        if (source.ErrorsInRow < MaxErrorsInRow) return;

        source.SkipUntil = now + SkipAfterErrors;
        logger.LogWarning(PipelineEvents.SourceFailing, "Source {Source} failed {Count} times in a row: {Error}",
            source.Name, source.ErrorsInRow, source.LastError);
    }

    private static string Normalize(string text) =>
        string.Join(' ', text.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
