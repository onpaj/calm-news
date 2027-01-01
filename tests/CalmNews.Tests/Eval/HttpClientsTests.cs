using System.Net;
using CalmNews.Infrastructure;
using Polly.Timeout;

namespace CalmNews.Tests.Eval;

public class HttpClientsTests
{
    private sealed class SlowHttp : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException();
        }
    }

    private static Task<HttpResponseMessage> Post(HttpMessageHandler handler, TimeSpan timeout) =>
        HttpClients.Api("https://api.test/", handler, timeout, retryDelay: TimeSpan.FromMilliseconds(1))
            .PostAsync("x", new StringContent("{}"), TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData((HttpStatusCode)529)]
    public async Task Repeats_a_request_the_api_refused(HttpStatusCode status)
    {
        var http = new StubHttp((status, ""), (HttpStatusCode.OK, "{}"));

        Assert.Equal(HttpStatusCode.OK, (await Post(http, TimeSpan.FromSeconds(10))).StatusCode);
    }

    [Fact]
    public async Task Does_not_repeat_a_timed_out_request_that_may_already_be_billed()
    {
        var http = new SlowHttp();

        await Assert.ThrowsAsync<TimeoutRejectedException>(() => Post(http, TimeSpan.FromMilliseconds(50)));

        Assert.Equal(1, http.Calls);
    }
}
