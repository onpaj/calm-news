using System.Text.Json;

namespace CalmNews.Core.Llm;

public static class StructuredCall
{
    private const string CompleteStopReason = "end_turn";

    /// <summary>Repeats the request until the reply is complete and valid. A failed call is not repeated here; the client does that where it is safe.</summary>
    public static async Task<LlmOutcome<T>> RunAsync<T>(
        ILlmClient llm, LlmRequest request, Func<LlmResponse, T> parse, int maxAttempts, CancellationToken ct)
        where T : class
    {
        var usage = LlmUsage.Zero;
        var error = "";
        // A single paid attempt makes the whole outcome paid, so the paid ceiling is never under-counted.
        var isLocal = true;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            LlmResponse response;
            try
            {
                response = await llm.CompleteAsync(request, ct);
            }
            catch (LlmException e)
            {
                return new LlmOutcome<T>(
                    null, e.Message, usage + e.Usage, IsApiFailure: true,
                    IsFree: e.IsFree && usage == LlmUsage.Zero, IsLocal: isLocal && e.IsLocal);
            }

            usage += response.Usage;
            isLocal &= response.IsLocal;
            if (response.StopReason != CompleteStopReason)
            {
                error = $"stop_reason = {response.StopReason}";
                continue;
            }

            try
            {
                return new LlmOutcome<T>(parse(response), null, usage, IsLocal: isLocal);
            }
            catch (JsonException e)
            {
                error = $"neplatný výstup: {e.Message}";
            }
        }

        return new LlmOutcome<T>(null, error, usage, IsLocal: isLocal);
    }
}
