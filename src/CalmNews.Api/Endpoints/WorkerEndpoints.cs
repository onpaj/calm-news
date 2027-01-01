using System.Text.Json;
using CalmNews.Core;
using CalmNews.Core.Llm;
using CalmNews.Infrastructure.Llm;
using CalmNews.Infrastructure.Pipeline;

namespace CalmNews.Api.Endpoints;

/// <summary>What the local worker calls: it takes requests and brings back answers.</summary>
public static class WorkerEndpoints
{
    private const int MaxCapacity = 16;

    // Far above what one request can use, and far below where the daily totals would overflow.
    private const long MaxUsage = 100_000_000;
    private const int MaxReasonLength = 500;
    private static readonly TimeSpan PollWait = TimeSpan.FromSeconds(25);

    public static void MapWorker(this IEndpointRouteBuilder app)
    {
        var worker = app.MapGroup("/api/worker").AddEndpointFilter(Access.RequireWorker);
        worker.MapGet("/stats", StatsAsync);
        worker.MapPost("/claim", ClaimAsync);
        worker.MapPost("/heartbeat", Heartbeat);
        worker.MapPost("/stop", Stop);
        worker.MapPost("/results/{id:guid}", PostResultAsync);
    }

    /// <summary>Does not touch the hub: whoever watches is not the worker.</summary>
    private static async Task<IResult> StatsAsync(WorkerStatsQuery stats, CancellationToken ct) =>
        Results.Json(await stats.RunAsync(ct), CoreJson.Options);

    /// <summary>A long poll: answers as soon as there is work, and empty when there is none for a while.</summary>
    private static async Task<IResult> ClaimAsync(
        int? capacity, WorkerHub hub, IHostApplicationLifetime lifetime, CancellationToken ct)
    {
        if (capacity is not (>= 1 and <= MaxCapacity)) return Results.BadRequest($"capacity must be 1–{MaxCapacity}.");

        // A waiting claim must not hold up the shutdown.
        using var end = CancellationTokenSource.CreateLinkedTokenSource(ct, lifetime.ApplicationStopping);
        try
        {
            return Jobs(await hub.ClaimAsync(capacity.Value, PollWait, end.Token));
        }
        catch (OperationCanceledException) when (end.IsCancellationRequested)
        {
            return Jobs([]);
        }
    }

    private static IResult Jobs(IReadOnlyList<WorkerJob> jobs) => Results.Json(jobs, CoreJson.Options);

    private static IResult Heartbeat(WorkerHub hub)
    {
        hub.Touch();
        return Results.NoContent();
    }

    /// <summary>Does not touch the hub: a worker that has stopped must not count as connected.</summary>
    private static IResult Stop(WorkerHub hub)
    {
        hub.Stop();
        return Results.NoContent();
    }

    private static async Task<IResult> PostResultAsync(Guid id, HttpRequest request, WorkerHub hub, CancellationToken ct)
    {
        if (await ReadResultAsync(request, ct) is not { } result) return Results.BadRequest("Invalid result.");

        // Before completing: a worker that reports it is stopping must stay unavailable.
        hub.Touch();
        return hub.Complete(id, result) ? Results.NoContent() : Results.NotFound();
    }

    /// <returns>Null when the body is not a usable result.</returns>
    private static async Task<WorkerResult?> ReadResultAsync(HttpRequest request, CancellationToken ct)
    {
        try
        {
            var result = await JsonSerializer.DeserializeAsync<WorkerResult>(request.Body, CoreJson.Options, ct);
            return result is not null && IsValid(result) ? Storable(result) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool IsValid(WorkerResult result) =>
        (result.Response is null) != (result.Failure is null)
        && (result.Response is not { } response || IsValid(response));

    // The serializer does not refuse null items of a list, and the review would fail on one.
    private static bool IsValid(LlmResponse response) =>
        response.SearchResultUrls.All(url => url is not null)
        && IsSane(response.Usage.InputTokens) && IsSane(response.Usage.OutputTokens) && IsSane(response.Usage.Searches);

    private static bool IsSane(long used) => used is >= 0 and <= MaxUsage;

    // These two reach the database as they are. Rejecting the result would leave its request waiting for the timeout.
    private static WorkerResult Storable(WorkerResult result) => result with
    {
        Response = result.Response is { } response ? response with { StopReason = Storable(response.StopReason) } : null,
        Failure = result.Failure is { } failure ? failure with { Message = Storable(failure.Message) } : null,
    };

    private static string Storable(string text)
    {
        var clean = text.Replace("\0", "");
        if (clean.Length <= MaxReasonLength) return clean;

        // Half of a surrogate pair cannot be stored either.
        return clean[..(char.IsHighSurrogate(clean[MaxReasonLength - 1]) ? MaxReasonLength - 1 : MaxReasonLength)];
    }
}
