using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using CalmNews.Core.Llm;
using CalmNews.Infrastructure.Data;
using CalmNews.Infrastructure.Email;
using CalmNews.Infrastructure.Feeds;
using CalmNews.Infrastructure.Llm;
using CalmNews.Infrastructure.Pipeline;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(CalmNews.Tests.Integration.Postgres))]

namespace CalmNews.Tests.Integration;

/// <summary>One server for all tests; every test gets its own database on it.</summary>
public sealed class Postgres : IAsyncLifetime
{
    // Every test has a pool of its own, which keeps its connections after the test, so the default of 100 is too few.
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("pgvector/pgvector:pg17")
        .WithCommand("-c", "max_connections=500")
        .Build();

    public string NewDatabase() => new Npgsql.NpgsqlConnectionStringBuilder(_container.GetConnectionString())
    {
        Database = "t" + Guid.NewGuid().ToString("N"),
        MaxPoolSize = 5,
    }.ConnectionString;

    public async ValueTask InitializeAsync() => await _container.StartAsync();

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}

/// <summary>The real application and database. Only the outside world is replaced: feeds, models, e-mail and the clock.</summary>
/// <param name="settings">Applied over the defaults below.</param>
public sealed class TestApp(Postgres postgres, IReadOnlyDictionary<string, string>? settings = null) : WebApplicationFactory<Program>
{
    public const string AdminKey = "test-admin-key";

    private readonly LogCapture _logs = new();

    public World World { get; } = new();
    public IReadOnlyCollection<LogEntry> Logs => _logs.Entries;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Default", postgres.NewDatabase());
        builder.UseSetting("Jobs:Enabled", "false");
        builder.UseSetting("Admin:Key", AdminKey);
        builder.UseSetting("BaseUrl", "https://calm.test");
        builder.UseSetting("Pipeline:MaxReviewsPerDay", "3");
        foreach (var (name, value) in settings ?? new Dictionary<string, string>()) builder.UseSetting(name, value);
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<ILoggerProvider>(_logs);
            services.AddSingleton<TimeProvider>(World);
            services.AddSingleton<ILlmClient>(World);
            services.AddSingleton<IEmailSender>(World);
            services.AddScoped<IFullTextClient>(_ => World);
            services.AddSingleton(new FeedClient(new HttpClient(World.Http)));
            services.AddSingleton(new EmbeddingClient(new HttpClient(World.Http) { BaseAddress = new Uri("https://embeddings.test/") }, "key"));
        });
    }

    public PipelineRunner Pipeline => Services.GetRequiredService<PipelineRunner>();

    public async Task<T> QueryAsync<T>(Func<CalmDbContext, Task<T>> query)
    {
        await using var scope = Services.CreateAsyncScope();
        return await query(scope.ServiceProvider.GetRequiredService<CalmDbContext>());
    }

    public Task<int> ChangeAsync(Action<CalmDbContext> change) => QueryAsync(db =>
    {
        change(db);
        return db.SaveChangesAsync();
    });
}

/// <param name="Event">Name of the event, or null when the entry has none.</param>
public sealed record LogEntry(LogLevel Level, string? Event, string Message, bool HasException);

internal sealed class LogCapture : ILoggerProvider, ILogger
{
    private readonly ConcurrentQueue<LogEntry> _entries = new();

    public IReadOnlyCollection<LogEntry> Entries => _entries;

    public ILogger CreateLogger(string categoryName) => this;

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        _entries.Enqueue(new LogEntry(logLevel, eventId.Name, formatter(state, exception), exception is not null));

    public void Dispose()
    {
    }
}

public sealed class World : TimeProvider, ILlmClient, IEmailSender, IFullTextClient
{
    private const int Dimensions = 512;
    private readonly List<Item> _items = [];
    private readonly Lock _lock = new();

    public World() => Http = new Router(this);

    /// <param name="Angle">Direction of the embedding: articles with close angles are similar.</param>
    private sealed record Item(string Feed, string Title, string Perex, double Angle, double Significance, string Type, DateTimeOffset Published, string Category, string? Image, (string Keyword, string Kind)[]? Keywords);

    public HttpMessageHandler Http { get; }
    public DateTimeOffset Now { get; set; } = new(2027, 1, 4, 5, 0, 0, TimeSpan.Zero);
    public bool IsLlmDown { get; set; }
    public bool IsFailureFree { get; set; } = true;
    public string? FailsFor { get; set; }
    public bool IsEmailDown { get; set; }
    /// <summary>Sending neither succeeds nor fails until the caller gives up.</summary>
    public bool IsEmailStuck { get; set; }
    public Exception? EmailFailure { get; set; }
    public bool JoinsCandidates { get; set; }
    public string Verdict { get; set; } = "confirmed";
    public List<LlmRequest> Triages { get; } = [];
    public List<LlmRequest> Reviews { get; } = [];
    public List<(string To, EmailContentParts Content)> Emails { get; } = [];

    public override DateTimeOffset GetUtcNow() => Now;

    /// <param name="feed">Part of the feed address, such as "ct24".</param>
    public void Publish(string feed, string title, double angle, double significance = 5, string type = "news", string? perex = null, DateTimeOffset? at = null, string category = "economy", string? image = null, (string Keyword, string Kind)[]? keywords = null) =>
        _items.Add(new Item(feed, title, perex ?? $"Perex {feed} {title}", angle, significance, type, at ?? Now.AddMinutes(-30), category, image, keywords));

    /// <summary>Four economy events, one more than a section holds, and a sport event less significant than most of them.</summary>
    public void PublishEconomyAndSport(DateTimeOffset? at = null)
    {
        Publish("ct24", "Inflace", 0, 9, at: at);
        Publish("novinky", "Koruna", 1.2, 8, at: at);
        Publish("irozhlas", "Mzdy", 2.4, 7, at: at);
        Publish("denikn", "Úrokové sazby", 3.6, 6, at: at);
        Publish("e15", "Hokej", 4.8, 5.5, at: at, category: "sport");
    }

    public Task SendAsync(string to, EmailContentParts content, CancellationToken ct)
    {
        if (IsEmailStuck) return Task.Delay(Timeout.Infinite, ct);
        if (EmailFailure is { } failure) throw failure;
        if (IsEmailDown) throw new InvalidOperationException($"e-mail is down for {to}");
        Emails.Add((to, content));
        return Task.CompletedTask;
    }

    Task<string?> IFullTextClient.FetchAsync(string url, CancellationToken ct) => Task.FromResult<string?>("Plný text");

    public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct)
    {
        if (IsLlmDown || FailsFor is { } title && request.User.Contains(title, StringComparison.Ordinal)) throw new LlmException("down", LlmUsage.Zero, null, IsFailureFree);
        lock (_lock) (IsReview(request) ? Reviews : Triages).Add(request);
        return Task.FromResult(Answer(request));
    }

    /// <summary>What a model would say, without counting as a call to the API.</summary>
    public LlmResponse Answer(LlmRequest request)
    {
        var isReview = IsReview(request);
        return new LlmResponse("end_turn", isReview ? ReviewReply() : TriageReply(request), new LlmUsage(100, 10, isReview ? 2 : 0), ["https://urad.test/tz"]);
    }

    private static bool IsReview(LlmRequest request) => request.MaxSearches > 0;

    private string ReviewReply()
    {
        var json = Review.ReviewerTests.ReviewJson(["https://urad.test/tz"], "https://urad.test/tz");
        json["verdict"] = Verdict;
        json["neutral_title"] = "Ověřený titulek";
        return json.ToJsonString();
    }

    private string TriageReply(LlmRequest request)
    {
        var item = _items.First(i => request.User.Contains($"\"title\":\"{i.Title}\"", StringComparison.Ordinal));
        var json = TestData.TriageJson(item.Significance, item.Category, item.Keywords);
        json["content_type"] = item.Type;
        json["neutral_title"] = $"Věcně: {item.Title}";
        if (JoinsCandidates && request.User.Split("<events>") is [_, var events])
        {
            json["cluster_choice"] = (long)JsonNode.Parse(events.Split("</events>")[0])![0]!["id"]!;
        }

        return json.ToJsonString();
    }

    private sealed class Router(World world) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.RequestUri!.Host == "embeddings.test"
                ? world.Embeddings(JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!["input"]!.AsArray())
                : world.Feed(request.RequestUri.Host);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8) };
        }
    }

    private string Feed(string host) => $"""
        <rss version="2.0"><channel><title>T</title>{string.Concat(_items.Where(i => host.Contains(i.Feed)).Select(i =>
            $"<item><title>{i.Title}</title><link>https://{host}/{Uri.EscapeDataString(i.Title)}</link><description>{i.Perex}</description><pubDate>{i.Published:R}</pubDate>{Enclosure(i.Image)}</item>"))}</channel></rss>
        """;

    private static string Enclosure(string? image) => image is null ? "" : $"<enclosure url=\"{image}\" type=\"image/jpeg\"/>";

    private string Embeddings(JsonArray input) => new JsonObject
    {
        ["data"] = new JsonArray([.. input.Select((text, index) => (JsonNode)new JsonObject { ["index"] = index, ["embedding"] = Vector((string)text!) })]),
        ["usage"] = new JsonObject { ["total_tokens"] = 5 },
    }.ToJsonString();

    private JsonArray Vector(string text)
    {
        var angle = _items.First(i => text.StartsWith(i.Title + "\n", StringComparison.Ordinal)).Angle;
        return new JsonArray([.. Enumerable.Range(0, Dimensions).Select(i => (JsonNode)(i switch { 0 => Math.Cos(angle), 1 => Math.Sin(angle), _ => 0 }))]);
    }
}
