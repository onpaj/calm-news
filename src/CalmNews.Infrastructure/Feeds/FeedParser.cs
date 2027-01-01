using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using AngleSharp.Html.Parser;
using CalmNews.Core.Articles;

namespace CalmNews.Infrastructure.Feeds;

/// <param name="Skipped">Items without a usable title, link or date.</param>
public record ParsedFeed(IReadOnlyList<Article> Articles, int Skipped);

/// <summary>Reads RSS 2.0 and Atom. Elements are matched by local name, so namespace variations do not matter.</summary>
public static partial class FeedParser
{
    // Some feeds carry whole articles. Models have a limit, each character is paid for, and the index has a limit for links.
    private const int MaxTitleLength = 500;
    private const int MaxPerexLength = 2_000;
    private const int MaxUrlLength = 2_000;

    private static readonly XmlReaderSettings Settings = new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };

    public static ParsedFeed Parse(string xml, string source) => Parse(new StringReader(xml), source);

    /// <exception cref="XmlException">The document is not well-formed XML.</exception>
    public static ParsedFeed Parse(TextReader input, string source)
    {
        using var reader = XmlReader.Create(input, Settings);
        var items = XDocument.Load(reader).Descendants()
            .Where(element => element.Name.LocalName is "item" or "entry")
            .Select(item => ToArticle(item, source))
            .ToList();
        var articles = items.OfType<Article>().ToList();
        return new ParsedFeed(articles, items.Count - articles.Count);
    }

    private static Article? ToArticle(XElement item, string source)
    {
        var title = PlainText(Value(item, "title"));
        var url = UrlCanonicalizer.Canonicalize(Link(item));
        var published = Date(Value(item, "pubDate", "published", "date", "updated"));
        if (title.Length == 0 || url is null || url.Length > MaxUrlLength || published is null) return null;

        string[] categories = [.. item.Elements()
            .Where(e => e.Name.LocalName == "category")
            .Select(e => PlainText((string?)e.Attribute("term") ?? e.Value))
            .Where(category => category.Length > 0)
            .Distinct()];
        return new Article(url, source, Cut(title, MaxTitleLength), Cut(PlainText(Value(item, "description", "summary")), MaxPerexLength), published.Value, categories,
            FeedImage.Find(item, MaxUrlLength));
    }

    private static string Cut(string text, int length)
    {
        if (text.Length <= length) return text;
        // Half of a surrogate pair is not valid text and the database would refuse it.
        return text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];
    }

    private static string Value(XElement item, params string[] names) =>
        names.Select(name => item.Elements().FirstOrDefault(e => e.Name.LocalName == name)?.Value)
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "";

    private static string Link(XElement item)
    {
        var links = item.Elements().Where(e => e.Name.LocalName == "link").ToList();
        var atomLink = links.FirstOrDefault(e => (string?)e.Attribute("rel") is null or "alternate" && e.Attribute("href") is not null);
        return (string?)atomLink?.Attribute("href")
            ?? links.Select(e => e.Value).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))
            ?? "";
    }

    private static DateTimeOffset? Date(string value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date) ? date : null;

    private static string PlainText(string html) =>
        Whitespace().Replace(new HtmlParser().ParseDocument(html).Body?.TextContent ?? "", " ").Trim();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
