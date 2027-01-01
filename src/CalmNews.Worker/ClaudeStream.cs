using System.Text.Json.Nodes;
using CalmNews.Core;
using CalmNews.Core.Llm;

namespace CalmNews.Worker;

/// <summary>
/// The CLI is not logged in, would not run on the subscription, or would have more tools than allowed.
/// The worker must stop.
/// </summary>
public class UnsafeCliException(string message) : Exception(message);

/// <summary>Makes sense of the messages the CLI prints with --output-format stream-json.</summary>
public static class ClaudeStream
{
    private const int MaxMessageLength = 500;
    private const string WebSearch = "WebSearch";
    private const string PaidUsageMessage = "The subscription is using paid extra usage.";

    private static readonly IReadOnlyList<string> AllowedTools = ["StructuredOutput", WebSearch];

    /// <summary>Anything missing or unexpected counts as unsafe.</summary>
    /// <exception cref="UnsafeCliException" />
    public static void CheckInit(JsonNode message)
    {
        if (Text(message, "apiKeySource") is not "none")
        {
            throw new UnsafeCliException("The CLI would not run on the subscription.");
        }

        if (Child(message, "tools") is not JsonArray tools || !tools.All(t => AllowedTools.Contains(AsText(t))))
        {
            throw new UnsafeCliException("The CLI would have more tools than allowed.");
        }

        if (Child(message, "mcp_servers") is not JsonArray { Count: 0 })
        {
            throw new UnsafeCliException("The CLI would connect to MCP servers.");
        }
    }

    /// <exception cref="UnsafeCliException">The CLI is not logged in.</exception>
    /// <param name="errorOutput">Explains a failure that has no text in the result.</param>
    /// <param name="privateText">Must not be in the result. A message is cut only after it is hidden, or a part could stay.</param>
    public static WorkerResult Read(IReadOnlyList<JsonNode> messages, LlmRequest request, string errorOutput, PrivateText privateText)
    {
        var result = OfType(messages, "result").LastOrDefault();
        if (!IsFalse(Child(result, "is_error")) || Child(result, "structured_output") is not JsonObject answer)
        {
            return new WorkerResult(Failure: ReadFailure(messages, result, errorOutput, privateText));
        }

        if (ReadPaidUsage(messages) is { } paidUsage)
        {
            return new WorkerResult(Failure: paidUsage);
        }

        // The model only hears about its limit in the prompt, so going a little over is tolerated.
        var searches = CountSearches(messages);
        if (searches > 2 * request.MaxSearches)
        {
            return Failed(WorkerFailureKind.Error, $"The model searched {searches} times, {request.MaxSearches} were allowed.");
        }

        if (privateText.IsIn(answer))
        {
            return Failed(WorkerFailureKind.Error, "The answer contains private data of the owner.");
        }

        IReadOnlyList<string> urls = [.. ReadSearchUrls(messages).Where(url => !privateText.IsIn(url))];
        return new WorkerResult(new LlmResponse("end_turn", answer.ToJsonString(CoreJson.Options), ReadUsage(result), urls));
    }

    /// <summary>For a run that was ended before its result.</summary>
    internal static WorkerResult Interrupted(IReadOnlyList<JsonNode> messages, WorkerFailureKind kind, string message) =>
        ReadPaidUsage(messages) is { } paidUsage ? new WorkerResult(Failure: paidUsage) : Failed(kind, message);

    internal static WorkerResult Failed(WorkerFailureKind kind, string message) =>
        new(Failure: new WorkerFailure(kind, Cut(message)));

    internal static bool IsInit(JsonNode message) =>
        Text(message, "type") == "system" && Text(message, "subtype") == "init";

    internal static IEnumerable<JsonNode> OfType(IEnumerable<JsonNode> messages, string type) =>
        messages.Where(m => Text(m, "type") == type);

    private static WorkerFailure ReadFailure(IReadOnlyList<JsonNode> messages, JsonNode? result, string errorOutput, PrivateText privateText)
    {
        var isUnreadable = ClaudeMessage.IsDamaged(result);
        // Unless the CLI reports an error, the text is an answer of the model, which the worker must not log.
        var reason = isUnreadable ? "The result of the CLI cannot be read."
            : result is null || IsTrue(Child(result, "is_error")) ? Text(result, "result")
            : "The CLI gave no structured answer.";
        var message = Cut(privateText.Hide(string.IsNullOrWhiteSpace(reason) ? errorOutput : reason));
        var status = Number(result, "api_error_status");
        if (status is 401 or 403 || OfType(messages, "assistant").Any(m => Text(m, "error") == "authentication_failed"))
        {
            throw new UnsafeCliException(message);
        }

        if (ReadPaidUsage(messages) is { } paidUsage)
        {
            return paidUsage;
        }

        var limit = LastLimit(messages);
        // allowed_warning only announces a limit.
        var isLimitReached = Text(limit, "status") is { } state && !state.StartsWith("allowed", StringComparison.Ordinal);
        if (isLimitReached || status is 429)
        {
            // While the limit is not reached, the time is only the end of its window, up to a week away.
            return new WorkerFailure(WorkerFailureKind.Limit, message, isLimitReached ? ReadTime(limit, "resetsAt") : null);
        }

        // Without any work of the model the failure says nothing about the input, unless the API refused the input itself.
        var hasWorked = Child(result, "modelUsage") is JsonObject { Count: > 0 };
        var mayBeTheInput = hasWorked || isUnreadable || status is 400 or 413;
        return new WorkerFailure(mayBeTheInput ? WorkerFailureKind.Error : WorkerFailureKind.Limit, message);
    }

    /// <summary>Runs go on past the limit when the owner pays for them, so an answer does not mean that all is well.</summary>
    private static WorkerFailure? ReadPaidUsage(IReadOnlyList<JsonNode> messages)
    {
        var limit = LastLimit(messages);
        // The status may still be an allowed one, but the limit is reached, so the time is the one to wait for.
        return IsTrue(Child(limit, "isUsingOverage"))
            ? new WorkerFailure(WorkerFailureKind.Limit, PaidUsageMessage, ReadTime(limit, "resetsAt"))
            : null;
    }

    private static JsonNode? LastLimit(IReadOnlyList<JsonNode> messages) =>
        Child(OfType(messages, "rate_limit_event").LastOrDefault(), "rate_limit_info");

    // The top-level usage of the result leaves out the calls made for searching; modelUsage has them all.
    private static LlmUsage ReadUsage(JsonNode? result) =>
        (Child(result, "modelUsage") as JsonObject ?? [])
            .Select(entry => new LlmUsage(
                Count(entry.Value, "inputTokens") + Count(entry.Value, "cacheReadInputTokens") + Count(entry.Value, "cacheCreationInputTokens"),
                Count(entry.Value, "outputTokens"),
                Count(entry.Value, "webSearchRequests")))
            .Aggregate(LlmUsage.Zero, (sum, usage) => sum + usage);

    private static IReadOnlyList<string> ReadSearchUrls(IReadOnlyList<JsonNode> messages) =>
        [.. OfType(messages, "user")
            .SelectMany(m => Items(Child(m, "tool_use_result"), "results"))
            .SelectMany(r => Items(r, "content"))
            .Select(c => Text(c, "url"))
            .OfType<string>()
            .Distinct()];

    private static int CountSearches(IReadOnlyList<JsonNode> messages) =>
        OfType(messages, "assistant")
            .SelectMany(m => Items(Child(m, "message"), "content"))
            .Count(c => Text(c, "type") == "tool_use" && Text(c, "name") == WebSearch);

    private static string Cut(string message) => message.Length > MaxMessageLength ? message[..MaxMessageLength] : message;

    private static DateTimeOffset? ReadTime(JsonNode? node, string name) =>
        Number(node, name) is { } seconds && seconds >= 0 && seconds <= DateTimeOffset.MaxValue.ToUnixTimeSeconds()
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : null;

    // The output belongs to another program and may change, so a value of another type counts as missing.

    private static JsonNode? Child(JsonNode? node, string name) => (node as JsonObject)?[name];

    private static IEnumerable<JsonNode?> Items(JsonNode? node, string name) => Child(node, name) as JsonArray ?? [];

    private static string? Text(JsonNode? node, string name) => AsText(Child(node, name));

    private static string? AsText(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    private static long? Number(JsonNode? node, string name) =>
        Child(node, name) is JsonValue value && value.TryGetValue(out long number) ? number : null;

    private static long Count(JsonNode? node, string name) => Number(node, name) ?? 0;

    private static bool IsTrue(JsonNode? node) => node is JsonValue value && value.TryGetValue(out bool flag) && flag;

    private static bool IsFalse(JsonNode? node) => node is JsonValue value && value.TryGetValue(out bool flag) && !flag;
}
