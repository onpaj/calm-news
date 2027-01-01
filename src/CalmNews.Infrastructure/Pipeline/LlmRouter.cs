using CalmNews.Core.Llm;
using CalmNews.Infrastructure.Llm;
using Microsoft.Extensions.Options;

namespace CalmNews.Infrastructure.Pipeline;

/// <param name="Client">Null when nobody may do the work now.</param>
/// <param name="Calls">How many calls the client may be used for.</param>
/// <param name="IsBudgetSpent">The reason is the daily ceiling of paid calls.</param>
public record LlmLane(ILlmClient? Client, int Calls, bool IsBudgetSpent);

/// <summary>Decides who may do the next calls of a stage, and records each call under whoever did it.</summary>
public class LlmRouter(WorkerHub hub, ILlmClient api, UsageLog usage, IOptions<PipelineOptions> options)
{
    private readonly PipelineOptions _options = options.Value;

    /// <param name="stage">Stages.Triage or Stages.Review.</param>
    public async Task<LlmLane> OpenAsync(string stage, int wanted, CancellationToken ct)
    {
        var route = RouteOf(stage);
        var localLeft = hub.IsAvailable ? route.MaxLocal - await usage.CallsTodayAsync(route.LocalStage, ct) : 0;
        var apiLeft = _options.ApiFallback ? route.MaxPaid - await usage.CallsTodayAsync(stage, ct) : 0;
        if (localLeft > 0)
        {
            var calls = Math.Min(wanted, localLeft);
            // The whole batch may fall back, so the API is open only if it could take all of it.
            return new LlmLane(new RoutedLlmClient(hub, apiLeft >= calls ? api : null), calls, IsBudgetSpent: false);
        }

        return apiLeft > 0
            ? new LlmLane(new RoutedLlmClient(null, api), Math.Min(wanted, apiLeft), IsBudgetSpent: false)
            : new LlmLane(null, 0, IsBudgetSpent: _options.ApiFallback);
    }

    public Task RecordAsync<T>(string stage, string model, LlmOutcome<T> outcome, CancellationToken ct) where T : class =>
        outcome.IsFree
            ? Task.CompletedTask
            : usage.AddAsync(outcome.IsLocal ? RouteOf(stage).LocalStage : stage, model, outcome.Usage, ct);

    private Route RouteOf(string stage) => stage switch
    {
        Stages.Triage => new Route(Stages.LocalTriage, _options.MaxLocalTriagesPerDay, _options.MaxTriagesPerDay),
        Stages.Review => new Route(Stages.LocalReview, _options.MaxLocalReviewsPerDay, _options.MaxReviewsPerDay),
        _ => throw new ArgumentOutOfRangeException(nameof(stage), stage, "Only triage and review are routed."),
    };

    private sealed record Route(string LocalStage, int MaxLocal, int MaxPaid);
}
