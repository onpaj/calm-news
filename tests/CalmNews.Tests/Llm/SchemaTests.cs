using System.Text.Json.Nodes;
using CalmNews.Core.Review;
using CalmNews.Core.Triage;

namespace CalmNews.Tests.Llm;

public class SchemaTests
{
    private static readonly string[] Unsupported = ["minimum", "maximum", "multipleOf", "maxItems", "oneOf", "nullable"];

    public static TheoryData<string> Schemas => [TriagePrompt.Schema().ToJsonString(), ReviewPrompt.Schema().ToJsonString()];

    // The API answers 400 to these keywords and to objects that are not closed.
    [Theory]
    [MemberData(nameof(Schemas))]
    public void Uses_only_what_structured_outputs_support(string schema)
    {
        foreach (var node in Objects(JsonNode.Parse(schema)!))
        {
            Assert.DoesNotContain(node, p => Unsupported.Contains(p.Key));
            if ((node["type"] as JsonValue)?.ToString() != "object") continue;
            Assert.False((bool)node["additionalProperties"]!);
            Assert.Equal(
                node["properties"]!.AsObject().Select(p => p.Key),
                node["required"]!.AsArray().Select(r => (string)r!));
        }
    }

    private static IEnumerable<JsonObject> Objects(JsonNode node) => node switch
    {
        JsonObject o => o.Where(p => p.Value is not null).SelectMany(p => Objects(p.Value!)).Prepend(o),
        JsonArray a => a.Where(i => i is not null).SelectMany(i => Objects(i!)),
        _ => [],
    };
}
