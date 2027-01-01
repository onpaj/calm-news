using System.Text.Json;
using CalmNews.Core.Articles;

namespace CalmNews.Core.Review;

public enum Verdict { Confirmed, SingleSource, Developing, Disputed, Misleading, LikelyFalse }

public enum ClaimStatus { Confirmed, Reported, Disputed, Speculation }

public enum Confidence { Low, Medium, High }

public record Claim(string Text, ClaimStatus Status, IReadOnlyList<string> Sources);

public record EventReview(
    Verdict Verdict,
    string NeutralTitle,
    string Summary,
    IReadOnlyList<Claim> Claims,
    string? PrimarySourceUrl,
    double HypeScore,
    string Context,
    string Unknowns,
    Confidence Confidence,
    IReadOnlyList<string> Sources)
{
    private const double MaxHype = 10;

    /// <summary>Links the model gave that appeared neither in search results nor among the event's articles.</summary>
    public IReadOnlyList<string> DroppedUrls { get; init; } = [];

    /// <param name="knownUrls">URLs the model really had in front of it.</param>
    /// <exception cref="JsonException">The reply does not have the expected shape or ranges.</exception>
    public static EventReview Parse(string json, IEnumerable<string> knownUrls)
    {
        var review = CoreJson.Parse<EventReview>(json);
        if (review.HypeScore is < 0 or > MaxHype) throw new JsonException($"hype_score = {review.HypeScore} is out of range.");

        var known = knownUrls.Select(UrlCanonicalizer.Canonicalize).OfType<string>().ToHashSet();
        var claimed = review.Claims.SelectMany(claim => claim.Sources)
            .Concat(review.Sources)
            .Concat(string.IsNullOrWhiteSpace(review.PrimarySourceUrl) ? [] : [review.PrimarySourceUrl]);

        return review with
        {
            Claims = [.. review.Claims.Select(claim => claim with { Sources = Verified(claim.Sources, known) })],
            Sources = Verified(review.Sources, known),
            PrimarySourceUrl = review.PrimarySourceUrl is { } url ? Verified([url], known).FirstOrDefault() : null,
            DroppedUrls = [.. claimed.Distinct().Where(link => Verified([link], known).Count == 0)],
        };
    }

    private static IReadOnlyList<string> Verified(IEnumerable<string> urls, HashSet<string> known) =>
        [.. urls.Select(UrlCanonicalizer.Canonicalize).OfType<string>().Where(known.Contains).Distinct()];
}
