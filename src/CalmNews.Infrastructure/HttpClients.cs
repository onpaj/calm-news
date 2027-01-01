using System.Net;
using CalmNews.Infrastructure.Feeds;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Polly;

namespace CalmNews.Infrastructure;

/// <summary>HTTP clients with timeouts and, for paid APIs, retries of 429 and 5xx that honour Retry-After.
/// A timed-out request is not repeated: the API may have finished and billed it.</summary>
public static class HttpClients
{
    private const string UserAgent = "calm-news/0.1 (+https://github.com/onpaj/calm-news)";
    private const long MaxDownloadBytes = 10 * 1024 * 1024;
    private const int ApiRetries = 4;
    private static readonly TimeSpan WebTimeout = TimeSpan.FromSeconds(20);

    // A review with several searches is one long request.
    private static readonly TimeSpan ApiAttemptTimeout = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan ApiRetryDelay = TimeSpan.FromSeconds(2);

    // Long-lived clients would otherwise keep using an outdated DNS record.
    private static readonly TimeSpan ConnectionLifetime = TimeSpan.FromMinutes(15);

    /// <summary>For publishers' sites: one connection per host and an honest name.</summary>
    public static HttpClient Web()
    {
        var http = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            MaxConnectionsPerServer = 1,
            ConnectCallback = PublicNetwork.ConnectAsync,
            PooledConnectionLifetime = ConnectionLifetime,
        })
        { Timeout = WebTimeout, MaxResponseContentBufferSize = MaxDownloadBytes };
        http.DefaultRequestHeaders.Add("User-Agent", UserAgent);
        return http;
    }

    public static HttpClient Anthropic() => Api("https://api.anthropic.com/");

    public static HttpClient OpenAi() => Api("https://api.openai.com/");

    private static HttpClient Api(string baseAddress) =>
        Api(baseAddress, new SocketsHttpHandler { PooledConnectionLifetime = ConnectionLifetime }, ApiAttemptTimeout, ApiRetryDelay);

    public static HttpClient Api(string baseAddress, HttpMessageHandler handler, TimeSpan attemptTimeout, TimeSpan retryDelay)
    {
        var pipeline = new ResiliencePipelineBuilder<HttpResponseMessage>()
            .AddRetry(new HttpRetryStrategyOptions
            {
                MaxRetryAttempts = ApiRetries,
                Delay = retryDelay,
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                ShouldHandle = args => ValueTask.FromResult(args.Outcome.Result is { } response
                    && (response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500)),
            })
            .AddTimeout(attemptTimeout)
            .Build();
        return new HttpClient(new ResilienceHandler(pipeline) { InnerHandler = handler })
        {
            BaseAddress = new Uri(baseAddress),
            Timeout = Timeout.InfiniteTimeSpan,
        };
    }
}
