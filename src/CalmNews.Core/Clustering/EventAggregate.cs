using CalmNews.Core.Triage;

namespace CalmNews.Core.Clustering;

/// <summary>
/// Provisional values read off 60 real pairs from 2027-01-01: from 0.82 up nearly all pairs were the same event,
/// and same events kept appearing down to about 0.62. To be replaced once the golden pairs are labelled by hand.
/// </summary>
public static class ClusteringThresholds
{
    public const double High = 0.82;
    public const double Low = 0.62;
}

/// <param name="ContentHash">Equal for articles with the same text, so copies can be recognised.</param>
public record EventMember(string Source, double SourceWeight, string ContentHash, TriageScore? Score);

public record EventAggregate(
    double Significance, double Sensationalism, double Negativity, IReadOnlyDictionary<string, double> Categories, int SourceCount)
{
    private const double MaxSignificance = 10;

    /// <summary>Null when no article of the event has a score yet.</summary>
    public static EventAggregate? Calculate(IReadOnlyCollection<EventMember> members)
    {
        EventMember[] scored = [.. members.Where(m => m.Score is not null)];
        if (scored.Length == 0) return null;

        var sources = CountSources([.. members.Select(m => (m.Source, m.ContentHash))]);
        var significance = EventSignificance.Calculate(
            scored.Max(m => m.Score!.Significance * m.SourceWeight), sources);
        return new EventAggregate(
            Math.Min(MaxSignificance, significance),
            Median(scored.Select(m => m.Score!.Sensationalism)),
            Median(scored.Select(m => m.Score!.Negativity)),
            TriageCategories.All.ToDictionary(c => c, c => scored.Average(m => m.Score!.Categories.GetValueOrDefault(c))),
            sources);
    }

    /// <summary>Outlets that only reprinted a text someone else already has do not confirm anything.</summary>
    public static int CountSources(IReadOnlyCollection<(string Source, string ContentHash)> articles)
    {
        var groups = articles.Select(a => a.Source).Distinct().ToDictionary(source => source, source => source);
        foreach (var copies in articles.GroupBy(a => a.ContentHash))
        {
            // A source with its own text as well stays independent.
            string[] onlyCopies = [.. copies.Select(a => a.Source).Distinct()
                .Where(source => articles.Where(a => a.Source == source).All(a => a.ContentHash == copies.Key))];
            foreach (var source in onlyCopies) groups[source] = "copy:" + copies.Key;
        }

        // A reprint adds nothing when another independent source in the event has the same text.
        return groups.Values.Distinct().Count(group =>
            !group.StartsWith("copy:", StringComparison.Ordinal)
            || !articles.Any(a => "copy:" + a.ContentHash == group && groups[a.Source] != group));
    }

    private static double Median(IEnumerable<double> values)
    {
        double[] sorted = [.. values.Order()];
        var middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }
}
