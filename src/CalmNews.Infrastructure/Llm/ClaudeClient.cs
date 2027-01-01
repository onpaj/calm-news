using System.Text.Json;
using System.Text.Json.Nodes;
using CalmNews.Core.Llm;
using Polly;

namespace CalmNews.Infrastructure.Llm;

/// <summary>
/// Messages API over plain JSON. A paused turn has to be sent back unchanged, which is trivial with
/// raw JSON and error-prone through typed response and request models.
/// </summary>
public class ClaudeClient(HttpClient http, string apiKey) : ILlmClient
{
    private const string ApiVersion = "2026-10-21";

    // The basic version returns result blocks directly. Newer ones filter results in code execution,
    // and links could then no longer be checked against what the search returned.
    private const string WebSearchTool = "web_search_20250305";
    private const int MaxContinuations = 8;

    public async Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct)
    {
        var body = Body(request);
        var usage = LlmUsage.Zero;
        var urls = new List<string>();
        for (var continuation = 0; ; continuation++)
        {
            var reply = await PostAsync(body, usage, ct);
            var content = reply["content"]?.AsArray() ?? [];
            usage += Usage(reply["usage"]);
            urls.AddRange(SearchUrls(content));

            var stopReason = (string?)reply["stop_reason"] ?? "";
            if (stopReason != "pause_turn" || continuation == MaxContinuations)
            {
                return new LlmResponse(stopReason, LastText(content), usage, [.. urls.Distinct()]);
            }

            body["messages"]!.AsArray().Add(
                (JsonNode)new JsonObject { ["role"] = "assistant", ["content"] = content.DeepClone() });
        }
    }

    private async Task<JsonNode> PostAsync(JsonObject body, LlmUsage spent, CancellationToken ct)
    {
        try
        {
            return await ApiHttp.PostAsync(
                http, "v1/messages", body, [("x-api-key", apiKey), ("anthropic-version", ApiVersion)], ct);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or JsonException or ExecutionRejectedException)
        {
            throw new LlmException(e.Message, spent, e, spent == LlmUsage.Zero && IsRefused(e));
        }
    }

    /// <summary>The API answered with an error or could not be reached. Anything else may have been worked on.</summary>
    private static bool IsRefused(Exception e) => e is HttpRequestException http
        && (http.StatusCode is not null and not System.Net.HttpStatusCode.OK
            || http.HttpRequestError is HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError or HttpRequestError.SecureConnectionError);

    private static JsonObject Body(LlmRequest request)
    {
        var body = new JsonObject
        {
            ["model"] = request.Model,
            ["max_tokens"] = request.MaxTokens,
            ["system"] = request.System,
            ["messages"] = new JsonArray(new JsonObject { ["role"] = "user", ["content"] = request.User }),
            ["output_config"] = new JsonObject
            {
                ["effort"] = request.Effort,
                ["format"] = new JsonObject { ["type"] = "json_schema", ["schema"] = request.Schema.DeepClone() },
            },
        };
        if (request.MaxSearches > 0)
        {
            body["tools"] = new JsonArray(new JsonObject
            {
                ["type"] = WebSearchTool,
                ["name"] = "web_search",
                ["max_uses"] = request.MaxSearches,
            });
        }

        return body;
    }

    // With server tools the answer is the last text block; earlier ones are commentary between searches.
    private static string LastText(JsonArray content) =>
        content.Where(block => (string?)block?["type"] == "text").Select(block => (string?)block!["text"]).LastOrDefault() ?? "";

    // A failed search has an error object instead of an array of results.
    private static IEnumerable<string> SearchUrls(JsonArray content) => content
        .Where(block => (string?)block?["type"] == "web_search_tool_result")
        .SelectMany(block => block!["content"] as JsonArray ?? [])
        .Select(result => (string?)result?["url"])
        .OfType<string>();

    private static LlmUsage Usage(JsonNode? usage) => new(
        Count(usage, "input_tokens") + Count(usage, "cache_read_input_tokens") + Count(usage, "cache_creation_input_tokens"),
        Count(usage, "output_tokens"),
        Count(usage?["server_tool_use"], "web_search_requests"));

    private static long Count(JsonNode? node, string name) => (long?)node?[name] ?? 0;
}
