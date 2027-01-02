using System.Collections.Frozen;
using System.Linq.Expressions;
using CalmNews.Core.Articles;
using CalmNews.Core.Profiles;
using CalmNews.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CalmNews.Infrastructure.Pipeline;

/// <param name="TopicLevels">The reader's level of each topic, which decides with the thresholds what is listed and in what order.</param>
public record EventFilter(
    DateTimeOffset From, DateTimeOffset To, Thresholds Thresholds, string? Category = null, string? Text = null, Guid? HideReadBy = null,
    IReadOnlyDictionary<string, int>? TopicLevels = null);

/// <summary>Events as readers see them. The web, the e-mail, RSS and MCP all ask here, so they agree with each other.</summary>
public class EventQuery(CalmDbContext db, TopicStore topics)
{
    /// <summary>Events that pass the filter, ordered by <see cref="TopicPreferences.Rank"/>, the latest first among equals.</summary>
    public async Task<IReadOnlyList<Cluster>> FindAsync(EventFilter filter, int limit, CancellationToken ct)
    {
        var (from, to) = (filter.From.ToUniversalTime(), filter.To.ToUniversalTime());
        var query = db.Clusters.AsNoTracking()
            .Where(c => c.Significance != null && c.LastArticleAt >= from && c.LastArticleAt <= to);
        if (!string.IsNullOrWhiteSpace(filter.Text))
        {
            var pattern = $"%{Escape(filter.Text.Trim())}%";
            query = query.Where(c => EF.Functions.ILike(c.NeutralTitle, pattern, "\\") || EF.Functions.ILike(c.Summary, pattern, "\\")
                || c.Articles.Any(a => db.ArticleKeywords.Any(k => k.ArticleId == a.Id && EF.Functions.ILike(k.Keyword, pattern, "\\"))));
        }
        if (filter.HideReadBy is { } reader)
        {
            // In SQL, so that a read event frees its place under the limit for the next one.
            var read = ReadBy(reader);
            query = query.Where(c => !read.Any(r => r.Id == c.Id));
        }

        // Thresholds and the order depend on the main category and the topics of each event, which is simpler to judge here than in SQL.
        var events = await query.Select(Listed).ToListAsync(ct);
        var levels = await TopicLevelsAsync(events, filter.TopicLevels, ct);
        return [.. events
            .Select(c => (Event: c, Level: levels.GetValueOrDefault(c.Id)))
            .Where(x => filter.Thresholds.Accepts(
                new EventFacts(x.Event.Significance!.Value, x.Event.Sensationalism, x.Event.Negativity, x.Event.Categories, x.Level)))
            .Where(x => filter.Category is null || MainCategory(x.Event) == filter.Category)
            .OrderByDescending(x => TopicPreferences.Rank(x.Event.Significance!.Value, x.Level))
            .ThenByDescending(x => x.Event.LastArticleAt)
            .Select(x => x.Event)
            .Take(limit)];
    }

    /// <summary>Topic level of each event. Events without a keyword the reader has a level for are missing, which counts as level 0.</summary>
    private async Task<IReadOnlyDictionary<long, double>> TopicLevelsAsync(
        IReadOnlyCollection<Cluster> events, IReadOnlyDictionary<string, int>? levels, CancellationToken ct)
    {
        if (levels is not { Count: > 0 }) return FrozenDictionary<long, double>.Empty;
        var keywords = await topics.KeywordsAsync([.. events.Select(c => c.Id)], ct, [.. levels.Keys]);
        return keywords.ToDictionary(k => k.Key, k => TopicPreferences.Level(k.Value.Select(x => x.Keyword), levels));
    }

    /// <summary>Events that pass the filter and are not in <paramref name="excluded"/>, as sections in the reader's order.</summary>
    public async Task<IReadOnlyList<CategorySection<Cluster>>> FindSectionsAsync(EventFilter filter, IReadOnlySet<long> excluded, CancellationToken ct) =>
        Sections((await FindAsync(filter, int.MaxValue, ct)).Where(c => !excluded.Contains(c.Id)), filter.Thresholds.CategoryOrder);

    /// <summary>Groups events already chosen, for example those of a stored digest. They keep the order they are given in.</summary>
    public static IReadOnlyList<CategorySection<Cluster>> Sections(
        IEnumerable<Cluster> events, IReadOnlyList<string> order, int perCategory = CategorySections.MaxPerCategory) =>
        CategorySections.Group(events, MainCategory, order, perCategory);

    public async Task<IReadOnlySet<long>> ReadIdsAsync(Guid profileId, IReadOnlyCollection<long> clusterIds, CancellationToken ct) =>
        (await ReadBy(profileId).Where(c => clusterIds.Contains(c.Id)).Select(c => c.Id).ToListAsync(ct)).ToHashSet();

    /// <summary>Events without a photo are not in the dictionary.</summary>
    public async Task<IReadOnlyDictionary<long, ArticlePhoto>> PhotosAsync(IReadOnlyCollection<long> eventIds, CancellationToken ct)
    {
        var rows = await db.Articles
            .Where(a => a.ClusterId != null && eventIds.Contains(a.ClusterId.Value) && a.ImageUrl != null)
            .Select(a => new
            {
                EventId = a.ClusterId!.Value,
                Photo = new ArticlePhoto(a.ImageUrl!, a.Source.Name, a.UrlCanonical, a.PublishedAt, a.Source.HasTinyImages),
            })
            .ToListAsync(ct);
        return rows.GroupBy(r => r.EventId, r => r.Photo).ToDictionary(g => g.Key, g => ArticlePhoto.Choose(g)!);
    }

    /// <summary>The same choice from articles that are already loaded, with their sources.</summary>
    public static ArticlePhoto? PhotoOf(IEnumerable<ArticleEntity> articles) => ArticlePhoto.Choose(articles
        .Where(a => a.ImageUrl != null)
        .Select(a => new ArticlePhoto(a.ImageUrl!, a.Source.Name, a.UrlCanonical, a.PublishedAt, a.Source.HasTinyImages)));

    /// <summary>A mark counts only while the event keeps the label the reader saw, so that an event that changed comes back.</summary>
    private IQueryable<Cluster> ReadBy(Guid profileId) =>
        db.Clusters.Where(c => db.EventReads.Any(r => r.ProfileId == profileId && r.ClusterId == c.Id && r.Verdict == c.Verdict));

    /// <summary>What a list shows. Without the centroid, which is most of the row and would be read for every event of the period.</summary>
    private static readonly Expression<Func<Cluster, Cluster>> Listed = c => new Cluster
    {
        Id = c.Id,
        LastArticleAt = c.LastArticleAt,
        ArticleCount = c.ArticleCount,
        SourceCount = c.SourceCount,
        Significance = c.Significance,
        Sensationalism = c.Sensationalism,
        Negativity = c.Negativity,
        Categories = c.Categories,
        NeutralTitle = c.NeutralTitle,
        Summary = c.Summary,
        ReviewedAt = c.ReviewedAt,
        Verdict = c.Verdict,
    };

    public static string MainCategory(Cluster cluster) =>
        cluster.Categories.Count == 0 ? "" : cluster.Categories.MaxBy(c => c.Value).Key;

    /// <summary>Events in the order of <paramref name="ids"/>, each once. Those that no longer exist are left out.</summary>
    public async Task<IReadOnlyList<Cluster>> ByIdsAsync(IReadOnlyCollection<long> ids, CancellationToken ct)
    {
        var events = await db.Clusters.AsNoTracking().Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);
        return [.. ids.Distinct().Where(events.ContainsKey).Select(id => events[id])];
    }

    private static string Escape(string text) => text.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
}
