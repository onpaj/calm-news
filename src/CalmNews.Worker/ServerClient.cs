using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CalmNews.Core;
using CalmNews.Core.Llm;

namespace CalmNews.Worker;

/// <summary>A server that cannot be used for now shows as HttpRequestException or as a timeout of the HTTP client.</summary>
/// <exception cref="WorkerSetupException">The server refused the worker key.</exception>
public interface IWorkerServer
{
    /// <summary>Waits a while for the first job. Empty when none came.</summary>
    Task<IReadOnlyList<WorkerJob>> ClaimAsync(int capacity, CancellationToken ct);

    Task HeartbeatAsync(CancellationToken ct);

    /// <returns>False when the server no longer wants the result.</returns>
    Task<bool> SendResultAsync(Guid id, WorkerResult result, CancellationToken ct);

    /// <summary>The worker ends. The server releases everything it still expects from it.</summary>
    Task StopAsync(CancellationToken ct);
}

public sealed class ServerClient(HttpClient http) : IWorkerServer
{
    private const string KeyHeader = "X-Worker-Key";

    // Above the 25 s for which the server holds a claim.
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(60);

    // A long-lived client would otherwise keep using an outdated DNS record.
    private static readonly TimeSpan ConnectionLifetime = TimeSpan.FromMinutes(15);

    public static HttpClient Connect(WorkerSettings settings) => Connect(settings, Handler());

    internal static HttpClient Connect(WorkerSettings settings, HttpMessageHandler handler)
    {
        var http = new HttpClient(handler) { BaseAddress = settings.Server, Timeout = RequestTimeout };
        http.DefaultRequestHeaders.Add(KeyHeader, settings.Key);
        return http;
    }

    // A redirect would take the key to another server.
    internal static SocketsHttpHandler Handler() =>
        new() { AllowAutoRedirect = false, PooledConnectionLifetime = ConnectionLifetime };

    public async Task<IReadOnlyList<WorkerJob>> ClaimAsync(int capacity, CancellationToken ct)
    {
        using var response = await PostAsync($"/api/worker/claim?capacity={capacity}", null, ct);
        response.EnsureSuccessStatusCode();
        try
        {
            return await response.Content.ReadFromJsonAsync<List<WorkerJob>>(CoreJson.Options, ct)
                ?? throw new JsonException("The answer is null.");
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            // For example the login page of a hotel network, maybe in an unknown encoding. The message of the exception could quote the answer.
            throw new HttpRequestException("The server sent something else than jobs.", e);
        }
    }

    /// <exception cref="WorkerSetupException">Also when the server is too old to have statistics.</exception>
    public async Task<WorkerStats> GetStatsAsync(CancellationToken ct)
    {
        using var response = CheckKey(await http.GetAsync("/api/worker/stats", ct));
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new WorkerSetupException("The server does not offer statistics yet. Update it to this version first.");
        }

        response.EnsureSuccessStatusCode();
        try
        {
            return await response.Content.ReadFromJsonAsync<WorkerStats>(CoreJson.Options, ct)
                ?? throw new JsonException("The answer is null.");
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            throw new HttpRequestException("The server sent something else than statistics.", e);
        }
    }

    public Task HeartbeatAsync(CancellationToken ct) => NotifyAsync("/api/worker/heartbeat", ct);

    public Task StopAsync(CancellationToken ct) => NotifyAsync("/api/worker/stop", ct);

    public async Task<bool> SendResultAsync(Guid id, WorkerResult result, CancellationToken ct)
    {
        using var content = JsonContent.Create(result, options: CoreJson.Options);
        using var response = await PostAsync($"/api/worker/results/{id}", content, ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }

        response.EnsureSuccessStatusCode();
        // Any other success comes from something between the worker and the server.
        return response.StatusCode == HttpStatusCode.NoContent
            ? true
            : throw new HttpRequestException("The server did not confirm the result.", null, response.StatusCode);
    }

    private async Task NotifyAsync(string path, CancellationToken ct)
    {
        using var response = await PostAsync(path, null, ct);
        response.EnsureSuccessStatusCode();
    }

    private async Task<HttpResponseMessage> PostAsync(string path, HttpContent? content, CancellationToken ct) =>
        CheckKey(await http.PostAsync(path, content, ct));

    private static HttpResponseMessage CheckKey(HttpResponseMessage response)
    {
        if (response.StatusCode != HttpStatusCode.Unauthorized)
        {
            return response;
        }

        response.Dispose();
        throw new WorkerSetupException("The server refused the worker key.");
    }
}
