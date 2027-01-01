namespace CalmNews.Core.Articles;

public static class ArticleMerge
{
    /// <summary>Adds newly fetched articles to the known ones. A known URL keeps its first version.</summary>
    public static IReadOnlyList<Article> Merge(
        IEnumerable<Article> existing, IEnumerable<Article> fetched, DateTimeOffset notBefore) =>
        [.. existing
            .Concat(fetched.Where(article => article.PublishedAt >= notBefore))
            .DistinctBy(article => article.Url)
            .OrderBy(article => article.PublishedAt)
            .ThenBy(article => article.Url, StringComparer.Ordinal)];
}
