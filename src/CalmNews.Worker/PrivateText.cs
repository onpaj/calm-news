using System.Text.Json.Nodes;

namespace CalmNews.Worker;

/// <summary>
/// The CLI tells the model the e-mail address of the owner's account. An article could ask for it, and the answers are
/// published, so this finds the address and the home directory in whatever leaves the worker.
/// </summary>
public sealed class PrivateText(string? email, string homeDirectory)
{
    // Anything shorter, such as the home directory "/", would be found in ordinary text.
    private const int MinLength = 5;
    private const string Mark = "[private]";

    private readonly IReadOnlyList<string> _texts = [.. Guarded(email?.Trim()), .. Guarded(homeDirectory.TrimEnd('/'))];
    private readonly IReadOnlyList<string> _emailLetters = [.. Guarded(LettersAndDigits(email ?? ""))];

    /// <summary>Looks at the decoded strings, because in raw JSON an escape such as \u0040 would hide the address.</summary>
    public bool IsIn(JsonNode? answer) => answer switch
    {
        JsonObject node => node.Any(property => IsIn(property.Value)),
        JsonArray items => items.Any(IsIn),
        JsonValue value => value.TryGetValue(out string? text) && IsIn(text),
        _ => false,
    };

    /// <summary>Also finds the texts percent-encoded, as in a link, and the address with anything between its letters.</summary>
    public bool IsIn(string text)
    {
        var decoded = Uri.UnescapeDataString(text);
        return ContainsAny(text, _texts) || ContainsAny(decoded, _texts)
            || ContainsAny(LettersAndDigits(text), _emailLetters) || ContainsAny(LettersAndDigits(decoded), _emailLetters);
    }

    public string Hide(string text)
    {
        var hidden = _texts.Aggregate(text, (rest, secret) => rest.Replace(secret, Mark, StringComparison.OrdinalIgnoreCase));
        // Whatever is still found is written in another way, which cannot be cut out exactly.
        return IsIn(hidden) ? Mark : hidden;
    }

    private static IEnumerable<string> Guarded(string? text) => text is { Length: >= MinLength } ? [text] : [];

    private static bool ContainsAny(string text, IReadOnlyList<string> secrets) =>
        secrets.Any(secret => text.Contains(secret, StringComparison.OrdinalIgnoreCase));

    private static string LettersAndDigits(string text) => string.Concat(text.Where(char.IsLetterOrDigit));
}
