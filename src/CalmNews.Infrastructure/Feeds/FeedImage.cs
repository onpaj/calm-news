using System.Globalization;
using System.Xml.Linq;
using AngleSharp.Html.Parser;

namespace CalmNews.Infrastructure.Feeds;

/// <summary>Finds the address of the publisher's photo of an item. Feeds say it in several ways.</summary>
internal static class FeedImage
{
    private static readonly XNamespace Media = "http://search.yahoo.com/mrss/";

    private const int TrackingPixelWidth = 1;

    private record Candidate(string? Url, string? Width = null);

    /// <returns>The widest usable photo, the first of equally wide ones, or null.</returns>
    public static string? Find(XElement item, int maxUrlLength) =>
        Enclosures(item).Concat(MediaElements(item)).Concat(ImageElements(item)).Concat(HtmlImages(item))
            .Select(candidate => (Url: Usable(candidate.Url, maxUrlLength), Width: Pixels(candidate.Width)))
            .Where(candidate => candidate.Url is not null && candidate.Width is not <= TrackingPixelWidth)
            .OrderByDescending(candidate => candidate.Width)
            .Select(candidate => candidate.Url)
            .FirstOrDefault();

    private static IEnumerable<Candidate> Enclosures(XElement item) => Children(item, "enclosure")
        .Where(e => IsImageType((string?)e.Attribute("type")))
        .Select(e => new Candidate((string?)e.Attribute("url"), (string?)e.Attribute("width")));

    private static IEnumerable<Candidate> MediaElements(XElement item) => item.Descendants()
        .Where(e => e.Name == Media + "content" || e.Name == Media + "thumbnail")
        .Where(e => (string?)e.Attribute("type") is not { } type || IsImageType(type))
        .Where(e => (string?)e.Attribute("medium") is null or "image")
        .Select(e => new Candidate((string?)e.Attribute("url"), (string?)e.Attribute("width")));

    private static IEnumerable<Candidate> ImageElements(XElement item) => Children(item, "image")
        .Select(e => new Candidate(Children(e, "url").FirstOrDefault()?.Value ?? e.Value));

    private static IEnumerable<Candidate> HtmlImages(XElement item) => Children(item, "description", "summary")
        .SelectMany(e => new HtmlParser().ParseDocument(e.Value).QuerySelectorAll("img[src]"))
        .Select(img => new Candidate(img.GetAttribute("src"), img.GetAttribute("width")));

    private static IEnumerable<XElement> Children(XElement parent, params string[] names) =>
        parent.Elements().Where(e => names.Contains(e.Name.LocalName));

    private static bool IsImageType(string? type) => type?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) is true;

    // The scheme is checked on its own: outside Windows "/a.jpg" is an absolute file address.
    private static string? Usable(string? url, int maxLength) =>
        Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.AbsoluteUri.Length <= maxLength
            ? uri.AbsoluteUri
            : null;

    private static int? Pixels(string? width) =>
        int.TryParse(width, NumberStyles.None, CultureInfo.InvariantCulture, out var pixels) ? pixels : null;
}
