namespace CalmNews.Core.Llm;

// What the server tells the statistics panel of the worker, serialized with CoreJson.Options.

/// <param name="CoolDownUntil">Set only while the cool-down lasts.</param>
/// <param name="ApiFallback">Whether the paid API may do what the worker cannot.</param>
/// <param name="Today">One row for each stage, also when it made no calls. A day is a UTC day.</param>
public record WorkerStats(
    DateTimeOffset Now, bool IsConnected, DateTimeOffset? CoolDownUntil, bool ApiFallback,
    WorkerActivity LastMinute, QueueStats Queue, IReadOnlyList<StageStats> Today);

/// <summary>Answers the worker brought back in the last minute.</summary>
/// <param name="Done">Includes the failed ones.</param>
public record WorkerActivity(int Done, int Failed, LlmUsage Usage);

/// <param name="Unscored">Articles ready to be scored by Claude.</param>
/// <param name="Preparing">Articles that come to the scoring after an embedding and clustering.</param>
/// <param name="DueReviews">Events waiting for a review.</param>
/// <param name="Unclaimed">Requests the worker has not taken yet.</param>
/// <param name="Running">Requests the worker is working on.</param>
public record QueueStats(int Unscored, int Preparing, int DueReviews, int Unclaimed, int Running);

/// <param name="MaxCalls">Null when the stage has no daily ceiling.</param>
/// <param name="IsLocal">Done on the subscription, so the cost is only what the API would have charged.</param>
/// <param name="CostUsd">By list prices. Null when the price of a model is not known.</param>
public record StageStats(string Stage, int Calls, int? MaxCalls, LlmUsage Usage, decimal? CostUsd, bool IsLocal);
