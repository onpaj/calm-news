namespace CalmNews.Core.Profiles;

/// <param name="Articles">How many articles of the event carry the keyword.</param>
public record EventKeyword(string Keyword, int Articles);

public record TopicLevel(string Keyword, int Level);

/// <summary>What a reader's "more" and "less" actions on topics do to events.</summary>
public static class TopicPreferences
{
    public const int MaxLevel = 6;
    public const double StepWeight = 0.05;
    public const int MaxTopicsPerEvent = 6;

    // Puts every minor event below every important one: more than the highest product, 10 × (1 + StepWeight × MaxLevel) = 13.
    private const double MinorRankOffset = 100;

    /// <summary>The keywords an action moves: carried by the most articles first, ties by ordinal order of the keyword.</summary>
    public static IReadOnlyList<string> Topics(IEnumerable<EventKeyword> keywords) =>
    [
        .. keywords
            .OrderByDescending(k => k.Articles)
            .ThenBy(k => k.Keyword, StringComparer.Ordinal)
            .Take(MaxTopicsPerEvent)
            .Select(k => k.Keyword),
    ];

    /// <summary>
    /// The highest level above 0 plus the lowest below 0, over the keywords the reader has a level for; 0 when there is none.
    /// Unlike an average, it never moves against an action, which also adds the event's new keywords at a level of ±1.
    /// </summary>
    public static double Level(IEnumerable<string> keywords, IReadOnlyDictionary<string, int> levels)
    {
        int[] known = [.. keywords.Where(levels.ContainsKey).Select(k => levels[k])];
        return known.Append(0).Max() + known.Append(0).Min();
    }

    /// <summary>1 + StepWeight × level; a factor below 1 counts as 1 from Thresholds.ImportantFrom up.</summary>
    public static double Factor(double level, double significance)
    {
        var factor = 1 + StepWeight * level;
        return significance >= Thresholds.ImportantFrom ? Math.Max(factor, 1) : factor;
    }

    /// <summary>What lists are ordered by, highest first: significance × Factor, and important events ahead of all others.</summary>
    public static double Rank(double significance, double level)
    {
        var rank = significance * Factor(level, significance);
        return significance >= Thresholds.ImportantFrom ? rank : rank - MinorRankOffset;
    }
}
