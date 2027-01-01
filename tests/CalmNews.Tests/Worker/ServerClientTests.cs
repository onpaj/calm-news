using System.Net;
using CalmNews.Core;
using CalmNews.Core.Llm;
using CalmNews.Worker;

namespace CalmNews.Tests.Worker;

public class ServerClientTests
{
    private static readonly WorkerSettings Settings = new(new Uri("https://calm.test"), "secret", 4);
    private static readonly WorkerJob Job = new(Guid.NewGuid(), new LlmRequest("model", "low", 100, "s", "Žluťoučký", Schema.Object()));
    private static readonly WorkerResult Result = new(new LlmResponse("end_turn", "{}", LlmUsage.Zero, []));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Claims_with_the_key_and_the_free_capacity()
    {
        var http = new StubHttp((HttpStatusCode.OK, CoreJson.Serialize<WorkerJob[]>([Job])));

        var claimed = Assert.Single(await Client(http).ClaimAsync(3, Ct));

        Assert.Equal((Job.Id, "Žluťoučký"), (claimed.Id, claimed.Request.User));
        var (message, _) = Assert.Single(http.Requests);
        Assert.Equal((HttpMethod.Post, "https://calm.test/api/worker/claim?capacity=3"), (message.Method, message.RequestUri?.ToString()));
        Assert.Equal(["secret"], message.Headers.GetValues("X-Worker-Key"));
    }

    [Fact]
    public async Task Sends_a_heartbeat()
    {
        var http = new StubHttp((HttpStatusCode.NoContent, ""));

        await Client(http).HeartbeatAsync(Ct);

        Assert.Equal("/api/worker/heartbeat", Assert.Single(http.Requests).Message.RequestUri?.AbsolutePath);
    }

    [Fact]
    public async Task Says_that_the_worker_has_stopped()
    {
        var http = new StubHttp((HttpStatusCode.NoContent, ""));

        await Client(http).StopAsync(Ct);

        var (message, _) = Assert.Single(http.Requests);
        Assert.Equal((HttpMethod.Post, "/api/worker/stop"), (message.Method, message.RequestUri?.AbsolutePath));
    }

    [Theory]
    [InlineData(HttpStatusCode.NoContent, true)]
    [InlineData(HttpStatusCode.NotFound, false)]
    public async Task Result_is_either_taken_or_no_longer_wanted(HttpStatusCode status, bool isTaken)
    {
        var http = new StubHttp((status, ""));

        Assert.Equal(isTaken, await Client(http).SendResultAsync(Job.Id, Result, Ct));

        var (message, body) = Assert.Single(http.Requests);
        Assert.Equal($"/api/worker/results/{Job.Id}", message.RequestUri?.AbsolutePath);
        Assert.Equal("end_turn", CoreJson.Parse<WorkerResult>(body).Response?.StopReason);
    }

    [Fact]
    public async Task Refused_key_is_a_setup_error()
    {
        foreach (var call in Calls(HttpStatusCode.Unauthorized))
        {
            Assert.Equal("The server refused the worker key.", (await Assert.ThrowsAsync<WorkerSetupException>(call)).Message);
        }
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.Redirect)]
    public async Task Other_failures_are_http_errors(HttpStatusCode status)
    {
        foreach (var call in Calls(status))
        {
            Assert.Equal(status, (await Assert.ThrowsAsync<HttpRequestException>(call)).StatusCode);
        }
    }

    [Theory]
    [InlineData("<html>Log in to the hotel network</html>")]
    [InlineData("null")]
    public async Task Claim_answered_by_something_else_is_an_http_error(string body) =>
        await Assert.ThrowsAsync<HttpRequestException>(() => Client(new StubHttp((HttpStatusCode.OK, body))).ClaimAsync(1, Ct));

    [Fact]
    public async Task Server_without_statistics_is_a_setup_error() =>
        await Assert.ThrowsAsync<WorkerSetupException>(() => Client(new StubHttp((HttpStatusCode.NotFound, ""))).GetStatsAsync(Ct));

    [Theory]
    [InlineData("<html>Log in</html>")]
    [InlineData("null")]
    public async Task Statistics_answered_by_something_else_are_an_http_error(string body) =>
        await Assert.ThrowsAsync<HttpRequestException>(() => Client(new StubHttp((HttpStatusCode.OK, body))).GetStatsAsync(Ct));

    [Fact]
    public async Task Claim_answered_in_an_unknown_encoding_is_an_http_error()
    {
        var page = new ByteArrayContent("[]"u8.ToArray());
        page.Headers.TryAddWithoutValidation("Content-Type", "text/html; charset=no-such-charset");
        var client = new ServerClient(ServerClient.Connect(Settings, new PageHttp(page)));

        await Assert.ThrowsAsync<HttpRequestException>(() => client.ClaimAsync(1, Ct));
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.Accepted)]
    public async Task Result_answered_by_something_else_is_an_http_error(HttpStatusCode status) =>
        await Assert.ThrowsAsync<HttpRequestException>(
            () => Client(new StubHttp((status, "<html>Log in</html>"))).SendResultAsync(Job.Id, Result, Ct));

    [Fact]
    public void Redirect_cannot_take_the_key_elsewhere()
    {
        using var handler = ServerClient.Handler();

        Assert.False(handler.AllowAutoRedirect);
    }

    private static ServerClient Client(StubHttp http) => new(ServerClient.Connect(Settings, http));

    private sealed class PageHttp(HttpContent page) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = page });
    }

    private static Func<Task>[] Calls(HttpStatusCode status) =>
    [
        () => Client(new StubHttp((status, ""))).ClaimAsync(1, Ct),
        () => Client(new StubHttp((status, ""))).HeartbeatAsync(Ct),
        () => Client(new StubHttp((status, ""))).StopAsync(Ct),
        () => Client(new StubHttp((status, ""))).GetStatsAsync(Ct),
        () => Client(new StubHttp((status, ""))).SendResultAsync(Job.Id, Result, Ct),
    ];
}
