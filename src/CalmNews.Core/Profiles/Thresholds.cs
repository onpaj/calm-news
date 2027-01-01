using CalmNews.Core.Triage;

namespace CalmNews.Core.Profiles;

public record EventFacts(
    double Significance, double Sensationalism, double Negativity, IReadOnlyDictionary<string, double> Categories,
    double TopicLevel = 0);

/// <summary>What one reader wants to see. Applied when reading, so changing it costs no model calls.</summary>
public record Thresholds
{
    private const double MaxScale = 10;
    private const double MaxCategoryWeight = 2;

    // Important news is shown even when it is bad news or on a topic the reader wants less of.
    public const double ImportantFrom = 6.5;

    public double MinSignificance { get; init; } = 5;
    public double MaxSensationalism { get; init; } = 7;
    public double MaxNegativity { get; init; } = MaxScale;

    /// <summary>Multiplies significance by main category. Zero hides the category, a missing one counts as 1.</summary>
    public Dictionary<string, double> Categories { get; init; } = [];

    /// <summary>Category keys in the order of the reader's sections. Missing ones follow in the default order.</summary>
    public List<string> CategoryOrder { get; init; } = [];

    public bool Accepts(EventFacts facts)
    {
        var main = facts.Categories.Count == 0 ? "" : facts.Categories.MaxBy(c => c.Value).Key;
        var weight = Categories.GetValueOrDefault(main, 1);
        return weight > 0
            && facts.Significance * weight * TopicPreferences.Factor(facts.TopicLevel, facts.Significance) >= MinSignificance
            && facts.Sensationalism <= MaxSensationalism
            && (facts.Negativity <= MaxNegativity || facts.Significance >= ImportantFrom);
    }

    public IReadOnlyList<string> Validate() =>
    [
        .. new[] { ("minSignificance", MinSignificance), ("maxSensationalism", MaxSensationalism), ("maxNegativity", MaxNegativity) }
            .Where(x => x.Item2 is not (>= 0 and <= MaxScale))
            .Select(x => $"{x.Item1} musí být 0–{MaxScale}."),
        .. Categories.Where(c => !TriageCategories.All.Contains(c.Key)).Select(c => $"Neznámá kategorie {c.Key}."),
        .. Categories.Where(c => c.Value is not (>= 0 and <= MaxCategoryWeight)).Select(c => $"Váha {c.Key} musí být 0–{MaxCategoryWeight}."),
        .. CategoryOrder.Where(c => !TriageCategories.All.Contains(c)).Select(c => $"Neznámá kategorie {c}."),
        .. CategoryOrder.GroupBy(c => c).Where(g => g.Count() > 1).Select(g => $"Kategorie {g.Key} je v pořadí víckrát."),
    ];
}
