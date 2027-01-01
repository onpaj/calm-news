using System.Net;
using CalmNews.Infrastructure.Feeds;
using CalmNews.Infrastructure.Llm;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Polly;

namespace CalmNews.Eval;

/// <summary>HTTP clients with timeouts and, for paid APIs, retries of 429 and 5xx that honour Retry-After.
/// A timed-out request is not repeated: the API may have finished and billed it.</summary>
public static class HttpClients
{
    private const string UserAgent = "calm-news/0.1 (+https://github.com/onpaj/calm-news)";
    private static readonly TimeSpan FeedTimeout = TimeSpan.FromSeconds(20);

    // A review with several searches is one long request.
    private static readonly TimeSpan ApiAttemptTimeout = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan ApiRetryDelay = TimeSpan.FromSeconds(2);
    private const int ApiRetries = 4;

    public static FeedClient Feeds()
    {
        var http = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All, MaxConnectionsPerServer = 1,
        }) { Timeout = FeedTimeout };
        http.DefaultRequestHeaders.Add("User-Agent", UserAgent);
        return new FeedClient(http);
    }

    public static ClaudeClient Claude() => new(Api("https://api.anthropic.com/"), Key("ANTHROPIC_API_KEY"));

    public static EmbeddingClient Embeddings() => new(Api("https://api.openai.com/"), Key("OPENAI_API_KEY"));

    private static string Key(string variable) =>
        Environment.GetEnvironmentVariable(variable) is { Length: > 0 } key
            ? key
            : throw new UserException($"Chybí proměnná prostředí {variable}.");

    private static HttpClient Api(string baseAddress) =>
        Api(baseAddress, new SocketsHttpHandler(), ApiAttemptTimeout, ApiRetryDelay);

    public static HttpClient Api(string baseAddress, HttpMessageHandler handler, TimeSpan attemptTimeout, TimeSpan retryDelay)
    {
        var services = new ServiceCollection();
        services.AddHttpClient("api", http =>
            {
                http.BaseAddress = new Uri(baseAddress);
                http.Timeout = Timeout.InfiniteTimeSpan;
            })
            .ConfigurePrimaryHttpMessageHandler(() => handler)
            .AddResilienceHandler("api", pipeline => pipeline
                .AddRetry(new HttpRetryStrategyOptions
                {
                    MaxRetryAttempts = ApiRetries,
                    Delay = retryDelay,
                    BackoffType = DelayBackoffType.Exponential,
                    UseJitter = true,
                    ShouldHandle = args => ValueTask.FromResult(args.Outcome.Result is { } response
                        && (response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500)),
                })
                .AddTimeout(attemptTimeout));
        return services.BuildServiceProvider().GetRequiredService<IHttpClientFactory>().CreateClient("api");
    }
}
