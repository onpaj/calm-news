using System.Text.Json.Nodes;

namespace CalmNews.Core.Llm;

public interface ILlmClient
{
    Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct);
}

/// <param name="MaxSearches">Web search is offered to the model only when this is above zero.</param>
public record LlmRequest(
    string Model, string Effort, int MaxTokens, string System, string User, JsonObject Schema, int MaxSearches = 0);

public record LlmResponse(
    string StopReason, string Text, LlmUsage Usage, IReadOnlyList<string> SearchResultUrls);

public record LlmUsage(long InputTokens, long OutputTokens, long Searches)
{
    public static readonly LlmUsage Zero = new(0, 0, 0);

    public static LlmUsage operator +(LlmUsage a, LlmUsage b) =>
        new(a.InputTokens + b.InputTokens, a.OutputTokens + b.OutputTokens, a.Searches + b.Searches);
}

public record ModelSettings(string Model, string Effort);

/// <summary>Either a value or the reason there is none; usage is counted in both cases.</summary>
public record LlmOutcome<T>(T? Value, string? Error, LlmUsage Usage) where T : class;
