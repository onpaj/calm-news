using CalmNews.Core.Profiles;
using CalmNews.Core.Triage;
using CalmNews.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CalmNews.Infrastructure.Pipeline;

/// <summary>What readers have taught about topics, and the topics of events.</summary>
public class TopicStore(CalmDbContext db)
{
    /// <summary>Keywords of each event that are not places, with the number of its articles that carry them. Events without any are missing.</summary>
    /// <param name="only">Leaves out every other keyword; null leaves out none.</param>
    public async Task<IReadOnlyDictionary<long, IReadOnlyList<EventKeyword>>> KeywordsAsync(
        IReadOnlyCollection<long> clusterIds, CancellationToken ct, IReadOnlyCollection<string>? only = null)
    {
        var wanted = db.ArticleKeywords.Where(k => k.Kind != KeywordKind.Place);
        if (only is not null) wanted = wanted.Where(k => only.Contains(k.Keyword));

        // An article carries a keyword once, so the rows of a group are distinct articles.
        var rows = await (
            from article in db.Articles
            where article.ClusterId != null && clusterIds.Contains(article.ClusterId.Value)
            join keyword in wanted on article.Id equals keyword.ArticleId
            group keyword by new { ClusterId = article.ClusterId!.Value, keyword.Keyword } into carried
            select new { carried.Key.ClusterId, carried.Key.Keyword, Articles = carried.Count() })
            .ToListAsync(ct);
        return rows.GroupBy(r => r.ClusterId).ToDictionary(
            g => g.Key, g => (IReadOnlyList<EventKeyword>)[.. g.Select(r => new EventKeyword(r.Keyword, r.Articles))]);
    }

    public async Task<IReadOnlyDictionary<string, int>> LevelsAsync(Guid profileId, CancellationToken ct) =>
        await db.TopicPreferences.AsNoTracking().Where(p => p.ProfileId == profileId)
            .ToDictionaryAsync(p => p.Keyword, p => p.Level, ct);

    /// <summary>Moves the event's topics by <paramref name="delta"/> and returns them with their new levels; null when there is no such shown event.</summary>
    public async Task<IReadOnlyList<TopicLevel>?> MoveAsync(
        Guid profileId, long clusterId, int delta, DateTimeOffset now, CancellationToken ct)
    {
        if (!await db.Clusters.AnyAsync(c => c.Id == clusterId && c.Significance != null, ct)) return null;

        var keywords = await KeywordsAsync([clusterId], ct);
        if (!keywords.TryGetValue(clusterId, out var carried)) return [];

        var topics = TopicPreferences.Topics(carried);
        // Together, so that a level of 0 is never seen and a failed action moves nothing and can be repeated.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var levels = await UpsertAsync(profileId, topics, delta, now.ToUniversalTime(), ct);
        await db.TopicPreferences.Where(p => p.ProfileId == profileId && p.Level == 0).ExecuteDeleteAsync(ct);
        await transaction.CommitAsync(ct);
        return [.. topics.Select(k => new TopicLevel(k, levels[k]))];
    }

    /// <summary>Forgets one keyword, or all of them when it is null.</summary>
    public Task ForgetAsync(Guid profileId, string? keyword, CancellationToken ct) =>
        db.TopicPreferences.Where(p => p.ProfileId == profileId && (keyword == null || p.Keyword == keyword)).ExecuteDeleteAsync(ct);

    /// <summary>One statement, so that actions made at the same moment all count.</summary>
    private async Task<Dictionary<string, int>> UpsertAsync(
        Guid profileId, IReadOnlyList<string> topics, int delta, DateTimeOffset now, CancellationToken ct)
    {
        // Rows are locked in one fixed order, so that actions on events sharing topics cannot deadlock.
        string[] keywords = [.. topics.Order(StringComparer.Ordinal)];
        var rows = await db.Database.SqlQuery<MovedTopic>($"""
            INSERT INTO topic_preferences (profile_id, keyword, level, updated_at)
            SELECT {profileId}, unnest({keywords}), {delta}, {now}
            ON CONFLICT (profile_id, keyword) DO UPDATE SET
                level = GREATEST({-TopicPreferences.MaxLevel}, LEAST({TopicPreferences.MaxLevel}, topic_preferences.level + excluded.level)),
                updated_at = excluded.updated_at
            RETURNING keyword, level
            """).ToListAsync(ct);
        return rows.ToDictionary(r => r.Keyword, r => r.Level);
    }

    private sealed record MovedTopic(string Keyword, int Level);
}
