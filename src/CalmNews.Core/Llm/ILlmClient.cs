using System.Text.Json.Nodes;

namespace CalmNews.Core.Llm;

public interface ILlmClient
{
    Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct);
}

/// <param name="MaxSearches">Web search is offered to the model only when this is above zero.</param>
/// <param name="IsLocalOnly">The worker already worked on this input, so it must not be paid for as well.</param>
public record LlmRequest(
    string Model, string Effort, int MaxTokens, string System, string User, JsonObject Schema, int MaxSearches = 0,
    bool IsLocalOnly = false);

public record LlmResponse(
    string StopReason, string Text, LlmUsage Usage, IReadOnlyList<string> SearchResultUrls, bool IsLocal = false);

public record LlmUsage(long InputTokens, long OutputTokens, long Searches)
{
    public static readonly LlmUsage Zero = new(0, 0, 0);

    public static LlmUsage operator +(LlmUsage a, LlmUsage b) =>
        new(a.InputTokens + b.InputTokens, a.OutputTokens + b.OutputTokens, a.Searches + b.Searches);
}

/// <summary>A call that did not go through. Usage holds what its earlier parts already cost.</summary>
/// <param name="isFree">The API certainly did no work. A timed-out request is not free: it may have been finished and billed.</param>
public class LlmException(string message, LlmUsage usage, Exception? inner, bool isFree = false, bool isLocal = false)
    : Exception(message, inner)
{
    public bool IsFree { get; } = isFree;
    public bool IsLocal { get; } = isLocal;
    public LlmUsage Usage { get; } = usage;
}

public record ModelSettings(string Model, string Effort);

/// <summary>Either a value or the reason there is none; usage is counted in both cases.</summary>
/// <param name="IsApiFailure">The API could not be used at all, as opposed to returning an unusable answer.</param>
/// <param name="IsFree">Nothing was billed, so the call does not count towards daily limits.</param>
/// <param name="IsLocal">Done, or refused, by the worker without touching the paid API.</param>
public record LlmOutcome<T>(
    T? Value, string? Error, LlmUsage Usage, bool IsApiFailure = false, bool IsFree = false, bool IsLocal = false) where T : class
{
    /// <summary>The worker could not take the work and nobody else was allowed to. Says nothing about the input.</summary>
    public bool IsRefusedByWorker => IsFree && IsLocal;
}
