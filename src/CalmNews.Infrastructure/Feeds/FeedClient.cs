using System.Net;
using System.Net.Http.Headers;
using System.Xml;

namespace CalmNews.Infrastructure.Feeds;

public record FeedSource(string Name, string FeedUrl, string Language, double Weight, bool HasTinyImages = false);

/// <summary>What the server said about the version it sent, returned to it with the next request.</summary>
public record FeedVersion(string? Etag, string? LastModified)
{
    public static readonly FeedVersion None = new(null, null);
}

/// <param name="Feed">Null when the feed has not changed or could not be read.</param>
public record FeedResult(FeedSource Source, ParsedFeed? Feed, string? Error, FeedVersion Version);

public class FeedClient(HttpClient http)
{
    /// <summary>A broken source must not stop the others, so its failure is returned, not thrown.</summary>
    public async Task<FeedResult> FetchAsync(FeedSource source, CancellationToken ct, FeedVersion? known = null)
    {
        known ??= FeedVersion.None;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, source.FeedUrl);
            if (known.Etag is not null) request.Headers.TryAddWithoutValidation("If-None-Match", known.Etag);
            if (known.LastModified is not null) request.Headers.TryAddWithoutValidation("If-Modified-Since", known.LastModified);

            using var response = await http.SendAsync(request, ct);
            if (response.StatusCode == HttpStatusCode.NotModified) return new FeedResult(source, null, null, known);
            response.EnsureSuccessStatusCode();

            // Decoded by the charset in the HTTP header, or UTF-8 without one.
            var xml = await response.Content.ReadAsStringAsync(ct);
            var feed = FeedParser.Parse(xml.TrimStart('\uFEFF', ' ', '\r', '\n'), source.Name);
            return new FeedResult(source, feed, null, new FeedVersion(
                Header(response.Headers, "ETag"), Header(response.Content.Headers, "Last-Modified")));
        }
        catch (Exception e) when (e is HttpRequestException or XmlException or InvalidOperationException
                                  || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            return new FeedResult(source, null, e.Message, known);
        }
    }

    private static string? Header(HttpHeaders headers, string name) =>
        headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;
}
