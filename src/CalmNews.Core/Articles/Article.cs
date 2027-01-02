namespace CalmNews.Core.Articles;

/// <param name="Url">Canonical URL; identifies the article everywhere.</param>
public record Article(
    string Url,
    string Source,
    string Title,
    string Perex,
    DateTimeOffset PublishedAt,
    IReadOnlyList<string> RssCategories,
    string? ImageUrl = null);
