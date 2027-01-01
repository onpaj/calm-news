using System.Text.Json;
using System.Text.Json.Nodes;

namespace CalmNews.Worker;

/// <summary>
/// Reads one line of the CLI's output. JsonNode reads lazily, so half of a surrogate pair or a repeated key
/// would throw only when somebody uses the value. Here such damage is found and removed at once.
/// </summary>
internal static class ClaudeMessage
{
    private const string DamageMark = "$damaged";

    /// <returns>
    /// Null when the line is not a JSON object. A damaged init or result message keeps only its type and subtype
    /// and is marked, because what is left of it must not be trusted. Other damaged messages lose just the damaged values.
    /// </returns>
    public static JsonObject? Parse(string line)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var message = Clean(document.RootElement)!.AsObject();
            return IsIntact(document.RootElement) || !MustBeIntact(message) ? message : Damaged(message);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static bool IsDamaged(JsonNode? message) => message is JsonObject known && known.ContainsKey(DamageMark);

    private static JsonObject Damaged(JsonObject message) => new()
    {
        ["type"] = message["type"]?.DeepClone(),
        ["subtype"] = message["subtype"]?.DeepClone(),
        [DamageMark] = true,
    };

    private static bool MustBeIntact(JsonObject message) =>
        ClaudeStream.IsInit(message) || ClaudeStream.OfType([message], "result").Any();

    private static bool IsIntact(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object =>
            element.EnumerateObject().Select(ReadName).ToList() is var names
            && !names.Contains(null)
            && names.Distinct().Count() == names.Count
            && element.EnumerateObject().All(p => IsIntact(p.Value)),
        JsonValueKind.Array => element.EnumerateArray().All(IsIntact),
        JsonValueKind.String => ReadText(element) is not null,
        _ => true,
    };

    /// <summary>Of a repeated key the last value is kept.</summary>
    private static JsonNode? Clean(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => new JsonObject(element.EnumerateObject()
            .Select(p => (Name: ReadName(p), p.Value))
            .Where(p => p.Name is not null)
            .GroupBy(p => p.Name!)
            .Select(g => KeyValuePair.Create(g.Key, Clean(g.Last().Value)))),
        JsonValueKind.Array => new JsonArray([.. element.EnumerateArray().Select(Clean)]),
        JsonValueKind.String => ReadText(element),
        _ => JsonNode.Parse(element.GetRawText()),
    };

    private static string? ReadText(JsonElement element) => OrNull(element.GetString);

    private static string? ReadName(JsonProperty property) => OrNull(() => property.Name);

    private static string? OrNull(Func<string?> read)
    {
        try
        {
            return read();
        }
        catch (InvalidOperationException)
        {
            // Half of a surrogate pair, which is no text.
            return null;
        }
    }
}
