namespace CalmNews.Core.Review;

/// <param name="LastVerdict">Null if the event has not been reviewed yet.</param>
public record ReviewCandidate(
    double Significance, int SourceCount, int ReviewCount, Verdict? LastVerdict, int SourceCountAtReview, DateTimeOffset? ReviewedAt);

/// <summary>Which events are worth an expensive review (chapter 5.6 of the plan).</summary>
public static class ReviewRules
{
    public const double MinSignificance = 5;
    public const int MaxReviews = 3;
    private const double AlwaysFrom = 6.5;
    private const int WideCoverage = 4;
    private const int CoverageGrowth = 2;
    private static readonly TimeSpan DevelopingAge = TimeSpan.FromHours(6);

    public static bool IsDue(ReviewCandidate item, DateTimeOffset now)
    {
        var isImportant = item.Significance >= AlwaysFrom
            || (item.SourceCount >= WideCoverage && item.Significance >= MinSignificance);
        if (!isImportant || item.ReviewCount >= MaxReviews) return false;
        if (item.LastVerdict is null) return true;

        return item.SourceCount >= CoverageGrowth * item.SourceCountAtReview
            || (item.LastVerdict == Verdict.Developing && now - item.ReviewedAt >= DevelopingAge);
    }
}
