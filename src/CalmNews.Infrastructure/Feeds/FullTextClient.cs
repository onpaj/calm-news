using System.Collections.Concurrent;
using System.Net;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using CalmNews.Core.Articles;

namespace CalmNews.Infrastructure.Feeds;

public interface IFullTextClient
{
    /// <summary>Null when the site does not allow it or the text cannot be read.</summary>
    Task<string?> FetchAsync(string url, CancellationToken ct);
}

public static class FullTextClientExtensions
{
    private const int MaxTexts = 3;

    /// <summary>Texts of at most three articles from different sources, by article URL.</summary>
    public static async Task<IReadOnlyDictionary<string, string>> FetchForEventAsync(
        this IFullTextClient client, IReadOnlyList<Article> articles, CancellationToken ct)
    {
        var texts = new Dictionary<string, string>();
        foreach (var article in articles.DistinctBy(a => a.Source))
        {
            if (texts.Count == MaxTexts) break;
            if (await client.FetchAsync(article.Url, ct) is { } text) texts[article.Url] = text;
        }

        return texts;
    }
}

/// <summary>Downloads an article for a review only. The text is passed to the model and never stored or shown.</summary>
public class FullTextClient(HttpClient http) : IFullTextClient
{
    private const string Agent = "calm-news";
    private const int MinLength = 200;
    private const int MaxLength = 12_000;
    private readonly ConcurrentDictionary<string, RobotsTxt> _robots = new();

    public async Task<string?> FetchAsync(string url, CancellationToken ct)
    {
        try
        {
            var uri = new Uri(url);
            if (!(await RobotsAsync(uri, ct)).IsAllowed(uri.PathAndQuery)) return null;

            var text = Extract(await http.GetStringAsync(uri, ct));
            return text.Length < MinLength ? null : text[..Math.Min(text.Length, MaxLength)];
        }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException
                                  || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            // The review works without the text, only with less to go on.
            return null;
        }
    }

    private async Task<RobotsTxt> RobotsAsync(Uri uri, CancellationToken ct)
    {
        var host = uri.GetLeftPart(UriPartial.Authority);
        if (_robots.TryGetValue(host, out var known)) return known;

        using var response = await http.GetAsync(host + "/robots.txt", ct);
        // RFC 9309: no file (4xx) means no limits, a server error means keep out.
        if ((int)response.StatusCode >= 500) return RobotsTxt.DisallowAll;
        var text = response.StatusCode == HttpStatusCode.OK ? await response.Content.ReadAsStringAsync(ct) : "";
        return _robots[host] = RobotsTxt.Parse(text, Agent);
    }

    private static string Extract(string html)
    {
        var document = new HtmlParser().ParseDocument(html);
        foreach (var noise in document.QuerySelectorAll("script, style, nav, header, footer, aside, form, figure")) noise.Remove();

        // The longest <article>: pages often use the same tag for teasers of other articles.
        var root = document.QuerySelectorAll("article").MaxBy(Length) is { } article && Length(article) >= MinLength
            ? article
            : document.Body;
        return string.Join('\n', Paragraphs(root));
    }

    private static int Length(IElement element) => Paragraphs(element).Sum(p => p.Length);

    private static IEnumerable<string> Paragraphs(IElement? root) =>
        root?.QuerySelectorAll("p").Select(p => p.TextContent.Trim()).Where(text => text.Length > 0) ?? [];
}
