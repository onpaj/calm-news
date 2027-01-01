namespace CalmNews.Core.Articles;

public static class UrlCanonicalizer
{
    private static readonly string[] TrackingPrefixes = ["utm_", "dop_"];

    private static readonly HashSet<string> TrackingNames =
        new(StringComparer.OrdinalIgnoreCase) { "fbclid", "gclid", "at_medium", "at_campaign" };

    /// <summary>Lower-cases the host and drops the fragment and tracking parameters. Null if not an absolute http(s) URL.</summary>
    public static string? Canonicalize(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;

        var query = string.Join('&', uri.Query.TrimStart('?')
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(parameter => !IsTracking(parameter.Split('=')[0])));

        return uri.GetLeftPart(UriPartial.Path) + (query.Length > 0 ? "?" + query : "");
    }

    private static bool IsTracking(string name) =>
        TrackingNames.Contains(name)
        || TrackingPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
}
