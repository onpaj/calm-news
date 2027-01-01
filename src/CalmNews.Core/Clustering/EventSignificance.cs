namespace CalmNews.Core.Clustering;

public static class EventSignificance
{
    private const double BonusPerSource = 0.5;
    private const double MaxBonus = 1.5;

    /// <summary>Highest source-weighted article score plus a bonus for each further source.</summary>
    public static double Calculate(IReadOnlyCollection<(double Significance, double SourceWeight, string Source)> articles) =>
        Calculate(articles.Max(a => a.Significance * a.SourceWeight), articles.Select(a => a.Source).Distinct().Count());

    public static double Calculate(double highestWeightedScore, int sourceCount) =>
        highestWeightedScore + Math.Min(MaxBonus, BonusPerSource * (sourceCount - 1));
}
