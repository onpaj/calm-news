using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using CalmNews.Core;
using CalmNews.Core.Llm;
using CalmNews.Infrastructure.Llm;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CalmNews.Tests.Integration;

public sealed class WorkerApiTests(Postgres postgres) : IAsyncDisposable
{
    private const string WorkerKey = "test-worker-key";
    private const string ClaimUrl = "/api/worker/claim?capacity=1";
    private const string HeartbeatUrl = "/api/worker/heartbeat";
    private const int MoreThanTheRateLimit = 150;

    private static readonly string ResultUrl = $"/api/worker/results/{Guid.NewGuid()}";
    private static readonly LlmResponse Response = new("end_turn", "Žluťoučký kůň", new LlmUsage(1, 2, 0), []);

    private TestApp _app = null!;
    private int _startupLogs;

    private WorkerHub Hub => _app.Services.GetRequiredService<WorkerHub>();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    private HttpClient Start(string? configuredKey = WorkerKey, string? sentKey = WorkerKey)
    {
        var settings = new Dictionary<string, string>();
        if (configuredKey is not null) settings["Worker:Key"] = configuredKey;
        _app = new TestApp(postgres, settings);
        var client = Client("X-Worker-Key", sentKey);
        _startupLogs = _app.Logs.Count;
        return client;
    }

    private HttpClient Client(string header, string? value)
    {
        var client = _app.CreateClient();
        if (value is not null) client.DefaultRequestHeaders.Add(header, value);
        return client;
    }

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private static Task<HttpResponseMessage> PostResultAsync(HttpClient client, Guid id, WorkerResult result) =>
        client.PostAsync($"/api/worker/results/{id}", Json(CoreJson.Serialize(result)), Ct);

    private static async Task<WorkerJob[]> ClaimAsync(HttpClient client, CancellationToken ct)
    {
        using var response = await client.PostAsync(ClaimUrl, null, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return CoreJson.Parse<WorkerJob[]>(await response.Content.ReadAsStringAsync(ct));
    }

    /// <summary>Puts a request in the queue, so that the following claim does not have to wait.</summary>
    private Task<LlmResponse> Execute()
    {
        Hub.Touch();
        return Hub.ExecuteAsync(new LlmRequest("model", "low", 100, "system", "Příliš žluťoučký", []), Ct);
    }

    /// <summary>Creating the test database logs an error of its own, so only what came after the start counts.</summary>
    private void AssertNoErrorLogged() => Assert.DoesNotContain(_app.Logs.Skip(_startupLogs), l => l.Level >= LogLevel.Error);

    /// <summary>Starts a claim with nothing to hand out and returns once the server is holding it.</summary>
    private async Task<Task<WorkerJob[]>> WaitingClaimAsync(HttpClient client, CancellationToken ct)
    {
        _app.World.Now = _app.World.Now.AddSeconds(1);
        var claim = ClaimAsync(client, ct);
        while (Hub.Status.LastSeenAt != _app.World.Now)
        {
            if (claim.IsCompleted) await claim;
            await Task.Delay(10, Ct);
        }

        return claim;
    }

    [Theory]
    [InlineData(ClaimUrl, null)]
    [InlineData(ClaimUrl, "wrong")]
    [InlineData(HeartbeatUrl, null)]
    [InlineData(HeartbeatUrl, "wrong")]
    [InlineData("result", null)]
    [InlineData("result", "wrong")]
    public async Task Worker_endpoints_refuse_a_missing_or_wrong_key(string url, string? key)
    {
        var client = Start(sentKey: key);

        var response = await client.PostAsync(url == "result" ? ResultUrl : url, Json("{}"), Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(Hub.Status.LastSeenAt);
    }

    [Theory]
    [InlineData(null, "anything")]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData(null, null)]
    public async Task Nobody_gets_in_without_a_configured_key(string? configured, string? sent)
    {
        var client = Start(configured, sent);

        var response = await client.PostAsync(HeartbeatUrl, null, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Admin_key_does_not_open_the_worker_endpoints()
    {
        Start();
        foreach (var header in new[] { "X-Admin-Key", "X-Worker-Key" })
        {
            var response = await Client(header, TestApp.AdminKey).PostAsync(HeartbeatUrl, null, Ct);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }

    [Fact]
    public async Task Request_goes_out_and_its_answer_comes_back()
    {
        var client = Start();
        var call = Execute();

        var job = Assert.Single(await ClaimAsync(client, Ct));
        var posted = await PostResultAsync(client, job.Id, new WorkerResult(Response));

        Assert.Equal("Příliš žluťoučký", job.Request.User);
        Assert.Equal(HttpStatusCode.NoContent, posted.StatusCode);
        Assert.Equal("Žluťoučký kůň", (await call).Text);
    }

    [Theory]
    [InlineData("")]
    [InlineData("?capacity=0")]
    [InlineData("?capacity=17")]
    [InlineData("?capacity=many")]
    public async Task Capacity_outside_the_range_is_rejected(string query)
    {
        var client = Start();

        var response = await client.PostAsync("/api/worker/claim" + query, null, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Late_result_is_not_found()
    {
        var client = Start();

        var response = await PostResultAsync(client, Guid.NewGuid(), new WorkerResult(Response));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.True(Hub.IsAvailable);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"response":{"stop_reason":"end_turn","text":"x","usage":{"input_tokens":1,"output_tokens":1,"searches":0},"search_result_urls":[]},"failure":{"kind":"error","message":"x"}}""")]
    [InlineData("""{"response":{"stop_reason":"end_turn","text":"x","usage":{"input_tokens":1,"output_tokens":1,"searches":0},"search_result_urls":[null]}}""")]
    [InlineData("""{"response":{"stop_reason":"end_turn"}}""")]
    [InlineData("""{"failure":{"kind":7,"message":"x"}}""")]
    [InlineData("""{"failure":{"kind":"error","message":null}}""")]
    [InlineData("null")]
    [InlineData("")]
    [InlineData("not json")]
    public async Task Malformed_result_is_rejected(string body)
    {
        var client = Start();
        var call = Execute();
        var job = Assert.Single(await ClaimAsync(client, Ct));

        var response = await client.PostAsync($"/api/worker/results/{job.Id}", Json(body), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain("Exception", await response.Content.ReadAsStringAsync(Ct));
        Assert.False(call.IsCompleted);
        AssertNoErrorLogged();
    }

    [Fact]
    public async Task Stopped_worker_is_unavailable_at_once()
    {
        var client = Start();
        var call = Execute();
        var job = Assert.Single(await ClaimAsync(client, Ct));

        await PostResultAsync(client, job.Id, new WorkerResult(Failure: new WorkerFailure(WorkerFailureKind.Stopped, "bye")));

        await Assert.ThrowsAsync<WorkerUnavailableException>(() => call);
        Assert.False(Hub.IsAvailable);
    }

    [Fact]
    public async Task Claim_of_a_disconnected_client_takes_nothing()
    {
        var client = Start();
        using var connection = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var abandoned = await WaitingClaimAsync(client, connection.Token);

        await connection.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => abandoned);
        _ = Execute();

        Assert.Single(await ClaimAsync(client, Ct));
        AssertNoErrorLogged();
    }

    [Fact]
    public async Task Waiting_claim_ends_when_the_application_stops()
    {
        var client = Start();
        var lifetime = _app.Services.GetRequiredService<IHostApplicationLifetime>();
        Task<WorkerJob[]>? claim = null;
        // Unlike Kestrel, the test server does not let requests finish before it disposes the services, so this holds the
        // shutdown until the answer is out. Callbacks run newest first: registered before the claim, it runs after the claim ends.
        // The limit is well within the long-poll, so a claim that completes was ended by the stopping.
        using var hold = lifetime.ApplicationStopping.Register(() => claim!.Wait(TimeSpan.FromSeconds(10), Ct));
        claim = await WaitingClaimAsync(client, Ct);

        await Task.Run(lifetime.StopApplication, Ct);

        Assert.True(claim.IsCompleted);
        Assert.Empty(await claim);
        AssertNoErrorLogged();
    }

    [Fact]
    public async Task Worker_is_not_rate_limited()
    {
        var client = Start();

        for (var i = 0; i < MoreThanTheRateLimit; i++)
        {
            Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync(HeartbeatUrl, null, Ct)).StatusCode);
        }
    }

    [Fact]
    public async Task Guessing_the_worker_key_is_rate_limited()
    {
        var client = Start(sentKey: "wrong");
        var statuses = new List<HttpStatusCode>();

        for (var i = 0; i < MoreThanTheRateLimit; i++) statuses.Add((await client.PostAsync(HeartbeatUrl, null, Ct)).StatusCode);

        Assert.Contains(HttpStatusCode.TooManyRequests, statuses);
    }

    [Fact]
    public async Task Worker_key_does_not_lift_the_limit_elsewhere()
    {
        var client = Start();
        var statuses = new List<HttpStatusCode>();

        for (var i = 0; i < MoreThanTheRateLimit; i++) statuses.Add((await client.GetAsync("/api/profile", Ct)).StatusCode);

        Assert.Contains(HttpStatusCode.TooManyRequests, statuses);
    }

    [Fact]
    public async Task Status_shows_the_worker()
    {
        var client = Start();
        (await client.PostAsync(HeartbeatUrl, null, Ct)).EnsureSuccessStatusCode();

        var status = (await Client("X-Admin-Key", TestApp.AdminKey).GetFromJsonAsync<JsonNode>("/api/admin/status", Ct))!;

        Assert.True((bool)status["worker"]!["isAvailable"]!);
        Assert.True((bool)status["limits"]!["apiFallback"]!);
        Assert.Equal(30, (int)status["limits"]!["maxLocalReviewsPerDay"]!);
        Assert.Equal(3000, (int)status["limits"]!["maxLocalTriagesPerDay"]!);
    }
}
