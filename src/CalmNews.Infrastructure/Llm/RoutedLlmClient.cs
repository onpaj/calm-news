using CalmNews.Core.Llm;

namespace CalmNews.Infrastructure.Llm;

/// <summary>Worker first, then the API. Null means that way is closed for these calls, and a local-only request never uses the API.</summary>
public class RoutedLlmClient(WorkerHub? worker, ILlmClient? api) : ILlmClient
{
    public async Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct)
    {
        var reason = "The local worker may not be used.";
        if (worker is not null)
        {
            try
            {
                return await worker.ExecuteAsync(request, ct);
            }
            catch (WorkerUnavailableException e)
            {
                reason = e.Message;
            }
        }

        return api is not null && !request.IsLocalOnly
            ? await api.CompleteAsync(request, ct)
            : throw new LlmException(reason, LlmUsage.Zero, null, isFree: true, isLocal: true);
    }
}
