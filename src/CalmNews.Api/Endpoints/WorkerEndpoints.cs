using System.Text.Json;
using CalmNews.Core;
using CalmNews.Core.Llm;
using CalmNews.Infrastructure.Llm;

namespace CalmNews.Api.Endpoints;

/// <summary>What the local worker calls: it takes requests and brings back answers.</summary>
public static class WorkerEndpoints
{
    private const int MaxCapacity = 16;
    private static readonly TimeSpan PollWait = TimeSpan.FromSeconds(25);

    public static void MapWorker(this IEndpointRouteBuilder app)
    {
        var worker = app.MapGroup("/api/worker").AddEndpointFilter(Access.RequireWorker);
        worker.MapPost("/claim", ClaimAsync);
        worker.MapPost("/heartbeat", Heartbeat);
        worker.MapPost("/results/{id:guid}", PostResultAsync);
    }

    /// <summary>A long poll: answers as soon as there is work, and empty when there is none for a while.</summary>
    private static async Task<IResult> ClaimAsync(
        int capacity, WorkerHub hub, IHostApplicationLifetime lifetime, CancellationToken ct)
    {
        if (capacity is < 1 or > MaxCapacity) return Results.BadRequest($"capacity must be 1–{MaxCapacity}.");

        // A waiting claim must not hold up the shutdown.
        using var end = CancellationTokenSource.CreateLinkedTokenSource(ct, lifetime.ApplicationStopping);
        try
        {
            return Jobs(await hub.ClaimAsync(capacity, PollWait, end.Token));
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

    private static async Task<IResult> PostResultAsync(Guid id, HttpRequest request, WorkerHub hub, CancellationToken ct)
    {
        if (await ReadResultAsync(request, ct) is not { } result) return Results.BadRequest("Invalid result.");

        // Before completing: a worker that reports it is stopping must stay unavailable.
        hub.Touch();
        return hub.Complete(id, result) ? Results.NoContent() : Results.NotFound();
    }

    /// <returns>Null when the body is not a result with exactly one of response and failure.</returns>
    private static async Task<WorkerResult?> ReadResultAsync(HttpRequest request, CancellationToken ct)
    {
        try
        {
            var result = await JsonSerializer.DeserializeAsync<WorkerResult>(request.Body, CoreJson.Options, ct);
            return result is not null && IsValid(result) ? result : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // The serializer does not refuse null items of a list, and the review would fail on one.
    private static bool IsValid(WorkerResult result) =>
        (result.Response is null) != (result.Failure is null)
        && result.Response?.SearchResultUrls.Any(url => url is null) != true;
}
