namespace CalmNews.Core.Llm;

// What the server and the local worker exchange, serialized with CoreJson.Options.

public record WorkerJob(Guid Id, LlmRequest Request);

/// <summary>
/// Limit means the subscription or the CLI cannot work for now; it says nothing about the input.
/// Stopped means the worker is shutting down.
/// </summary>
public enum WorkerFailureKind { Limit, Error, Stopped }

public record WorkerFailure(WorkerFailureKind Kind, string Message, DateTimeOffset? RetryAt = null);

/// <summary>Exactly one of the two is set.</summary>
public record WorkerResult(LlmResponse? Response = null, WorkerFailure? Failure = null);

public static class WorkerLimits
{
    public static readonly TimeSpan TriageTimeout = TimeSpan.FromMinutes(2);
    public static readonly TimeSpan ReviewTimeout = TimeSpan.FromMinutes(10);

    /// <summary>Only a review searches the web, and searching is what makes it slow.</summary>
    public static TimeSpan TimeoutFor(LlmRequest request) => request.MaxSearches > 0 ? ReviewTimeout : TriageTimeout;
}
