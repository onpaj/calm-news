using System.Net;
using CalmNews.Infrastructure.Feeds;
using CalmNews.Infrastructure.Llm;
using Microsoft.Extensions.DependencyInjection;

namespace CalmNews.Eval;

/// <summary>HTTP clients with timeouts and, for paid APIs, retries of 429 and 5xx that honour Retry-After.</summary>
public static class HttpClients
{
    private const string UserAgent = "calm-news/0.1 (+https://github.com/onpaj/calm-news)";
    private static readonly TimeSpan FeedTimeout = TimeSpan.FromSeconds(20);

    // A review with several searches is one long request.
    private static readonly TimeSpan ApiAttemptTimeout = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan ApiTotalTimeout = TimeSpan.FromMinutes(30);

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

    private static HttpClient Api(string baseAddress)
    {
        var services = new ServiceCollection();
        services.AddHttpClient("api", http =>
            {
                http.BaseAddress = new Uri(baseAddress);
                http.Timeout = Timeout.InfiniteTimeSpan;
            })
            .AddStandardResilienceHandler(options =>
            {
                options.AttemptTimeout.Timeout = ApiAttemptTimeout;
                options.TotalRequestTimeout.Timeout = ApiTotalTimeout;
                options.CircuitBreaker.SamplingDuration = ApiAttemptTimeout * 2;
            });
        return services.BuildServiceProvider().GetRequiredService<IHttpClientFactory>().CreateClient("api");
    }
}
