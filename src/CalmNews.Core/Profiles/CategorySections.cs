using CalmNews.Core.Triage;

namespace CalmNews.Core.Profiles;

/// <param name="Category">Key of the category, or empty for events without a known one.</param>
public record CategorySection<T>(string Category, IReadOnlyList<T> Events);

/// <summary>Splits events into one section per category, in the reader's order.</summary>
public static class CategorySections
{
    public const int MaxPerCategory = 3;

    /// <summary>Listed keys first, then the rest of <see cref="TriageCategories.All"/> in its own order.</summary>
    public static IReadOnlyList<string> FullOrder(IReadOnlyList<string> preferred) => [.. preferred.Union(TriageCategories.All)];

    /// <summary>Events without a known category are in the last section, whose key is empty. Empty sections are left out.</summary>
    /// <param name="events">Most significant first; they keep that order inside a section.</param>
    public static IReadOnlyList<CategorySection<T>> Group<T>(
        IEnumerable<T> events, Func<T, string> mainCategory, IReadOnlyList<string> order, int perCategory = MaxPerCategory)
    {
        var byCategory = events.ToLookup(e => mainCategory(e) is var key && TriageCategories.All.Contains(key) ? key : "");
        return [.. FullOrder(order).Append("")
            .Where(byCategory.Contains)
            .Select(key => new CategorySection<T>(key, [.. byCategory[key].Take(perCategory)]))];
    }
}
