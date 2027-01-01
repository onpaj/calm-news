using System.Xml;

namespace CalmNews.Infrastructure.Feeds;

public record FeedSource(string Name, string FeedUrl, string Language, double Weight);

public record FeedResult(FeedSource Source, ParsedFeed? Feed, string? Error);

public class FeedClient(HttpClient http)
{
    /// <summary>A broken source must not stop the others, so its failure is returned, not thrown.</summary>
    public async Task<FeedResult> FetchAsync(FeedSource source, CancellationToken ct)
    {
        try
        {
            // Decoded by the charset in the HTTP header, or UTF-8 without one.
            var xml = await http.GetStringAsync(source.FeedUrl, ct);
            return new FeedResult(source, FeedParser.Parse(xml.TrimStart('\uFEFF', ' ', '\r', '\n'), source.Name), null);
        }
        catch (Exception e) when (e is HttpRequestException or XmlException or InvalidOperationException
                                  || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return new FeedResult(source, null, e.Message);
        }
    }
}
