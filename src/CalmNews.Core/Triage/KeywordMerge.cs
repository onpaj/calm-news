namespace CalmNews.Core.Triage;

/// <summary>Joins the keywords of an event's articles into one list for readers.</summary>
public static class KeywordMerge
{
    /// <summary>The most shared come first. Ties keep the order of the articles and of the keywords in them.</summary>
    /// <param name="articles">Keywords of each article, the earliest article first.</param>
    public static IReadOnlyList<Keyword> Merge(IEnumerable<IReadOnlyList<Keyword>> articles) =>
        [.. articles.SelectMany(OfArticle)
            .GroupBy(k => k.Text, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(same => same.Count())
            .Select(same => new Keyword(MostFrequent(same.Select(k => k.Text)), MostFrequent(same.Select(k => k.Kind))))];

    /// <summary>A keyword repeated in one article must not outrank one that two articles share.</summary>
    private static IEnumerable<Keyword> OfArticle(IReadOnlyList<Keyword> keywords) =>
        keywords.Select(k => k with { Text = k.Text.Trim() })
            .Where(k => k.Text.Length > 0)
            .DistinctBy(k => k.Text, StringComparer.OrdinalIgnoreCase);

    /// <summary>The earliest on a tie: grouping and sorting are both stable.</summary>
    private static T MostFrequent<T>(IEnumerable<T> values) =>
        values.GroupBy(value => value).OrderByDescending(same => same.Count()).First().Key;
}
