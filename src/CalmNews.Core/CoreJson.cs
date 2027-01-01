using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Text.Unicode;

namespace CalmNews.Core;

/// <summary>Shared JSON settings: snake_case, strict about missing and null values, diacritics left readable.</summary>
public static partial class CoreJson
{
    public static readonly JsonSerializerOptions Options = Create();

    /// <exception cref="JsonException">Not the expected shape, or a string holds a NUL character, which the database refuses.</exception>
    public static T Parse<T>(string json)
    {
        if (EscapedNul().IsMatch(json)) throw new JsonException("The JSON contains a NUL character.");
        return JsonSerializer.Deserialize<T>(json, Options) ?? throw new JsonException("The JSON is null.");
    }

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    // An even number of backslashes before it means the text "u0000" and not the character.
    [GeneratedRegex(@"(?<!\\)(\\\\)*\\u0000")]
    private static partial Regex EscapedNul();

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            RespectNullableAnnotations = true,
            RespectRequiredConstructorParameters = true,
            // Keeps Czech letters as they are but still escapes < and >, which the prompts rely on.
            Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false));
        return options;
    }
}

/// <summary>Builds JSON schemas within the subset that structured outputs accept.</summary>
public static class Schema
{
    public static JsonObject Text(string? description = null) => Typed("string", description);

    public static JsonObject Number(string? description = null) => Typed("number", description);

    public static JsonObject NullableText(string description) =>
        new() { ["type"] = new JsonArray("string", "null"), ["description"] = description };

    public static JsonObject Enum<T>() where T : struct, System.Enum =>
        new()
        {
            ["type"] = "string",
            ["enum"] = new JsonArray([.. System.Enum.GetNames<T>()
                .Select(n => (JsonNode)JsonNamingPolicy.SnakeCaseLower.ConvertName(n))]),
        };

    public static JsonObject List(JsonObject items, string? description = null)
    {
        var list = Typed("array", description);
        list["items"] = items;
        return list;
    }

    public static JsonObject Object(params (string Name, JsonObject Schema)[] properties) =>
        new()
        {
            ["type"] = "object",
            ["properties"] = new JsonObject(properties.Select(p => KeyValuePair.Create<string, JsonNode?>(p.Name, p.Schema))),
            ["required"] = new JsonArray([.. properties.Select(p => (JsonNode)p.Name)]),
            ["additionalProperties"] = false,
        };

    private static JsonObject Typed(string type, string? description)
    {
        var schema = new JsonObject { ["type"] = type };
        if (description is not null) schema["description"] = description;
        return schema;
    }
}
