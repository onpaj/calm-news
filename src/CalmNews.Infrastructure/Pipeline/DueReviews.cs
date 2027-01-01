using CalmNews.Core.Review;
using CalmNews.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CalmNews.Infrastructure.Pipeline;

/// <summary>Events waiting for a review.</summary>
public static class DueReviews
{
    // An event that keeps failing must not eat the budget of the others.
    private const int MaxFailures = 3;

    // An older event will not get into a digest any more.
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);

    /// <returns>Ids of the events, the most important first.</returns>
    public static async Task<IReadOnlyList<long>> FindAsync(CalmDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        var since = now - MaxAge;
        var events = await db.Clusters.AsNoTracking()
            .Where(c => c.LastArticleAt >= since && c.Significance >= ReviewRules.MinSignificance && c.ReviewFailures < MaxFailures)
            .OrderByDescending(c => c.Significance).ThenByDescending(c => c.SourceCount)
            .Select(c => new { c.Id, c.Significance, c.SourceCount, c.ReviewCount, c.Verdict, c.SourceCountAtReview, c.ReviewedAt })
            .ToListAsync(ct);
        return [.. events.Where(c => ReviewRules.IsDue(new ReviewCandidate(
            c.Significance!.Value, c.SourceCount, c.ReviewCount, c.Verdict, c.SourceCountAtReview, c.ReviewedAt), now)).Select(c => c.Id)];
    }
}
