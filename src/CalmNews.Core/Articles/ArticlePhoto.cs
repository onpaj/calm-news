namespace CalmNews.Core.Articles;

/// <summary>A publisher's photo of one article, a candidate for the photo shown beside its event.</summary>
/// <param name="Source">Name of the publisher, shown as the credit.</param>
public record ArticlePhoto(string Url, string Source, string ArticleUrl, DateTimeOffset PublishedAt, bool IsTiny)
{
    /// <summary>The earliest one that is large enough; a tiny one is still better than none.</summary>
    public static ArticlePhoto? Choose(IEnumerable<ArticlePhoto> photos) =>
        photos.OrderBy(p => p.IsTiny).ThenBy(p => p.PublishedAt)
            .ThenBy(p => p.Url, StringComparer.Ordinal).ThenBy(p => p.ArticleUrl, StringComparer.Ordinal)
            .FirstOrDefault();
}
