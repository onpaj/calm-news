using CalmNews.Core.Llm;
using CalmNews.Infrastructure.Llm;
using Microsoft.Extensions.Time.Testing;

namespace CalmNews.Tests.Llm;

public class RoutedLlmClientTests
{
    private static readonly LlmRequest Request = new("model", "low", 100, "system", "user", []);

    private readonly WorkerHub _hub = new(new FakeTimeProvider(), isEnabled: true);
    private readonly FakeLlm _api = new(new LlmResponse("end_turn", "from api", LlmUsage.Zero, []));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Makes one call while a connected worker answers it with the result.</summary>
    private async Task<LlmResponse> CallAsync(ILlmClient? api, WorkerResult result)
    {
        _hub.Touch();
        var call = new RoutedLlmClient(_hub, api).CompleteAsync(Request, Ct);
        var job = Assert.Single(await _hub.ClaimAsync(1, TimeSpan.Zero, Ct));
        Assert.True(_hub.Complete(job.Id, result));
        return await call;
    }

    private static WorkerResult Failed(WorkerFailureKind kind) => new(Failure: new WorkerFailure(kind, "reason"));

    [Fact]
    public async Task Connected_worker_answers_instead_of_the_api()
    {
        var response = await CallAsync(_api, new WorkerResult(new LlmResponse("end_turn", "from worker", LlmUsage.Zero, [])));

        Assert.Equal(("from worker", true), (response.Text, response.IsLocal));
        Assert.Empty(_api.Requests);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Without_an_available_worker_the_api_answers(bool isWorkerOpen)
    {
        var response = await new RoutedLlmClient(isWorkerOpen ? _hub : null, _api).CompleteAsync(Request, Ct);

        Assert.Equal(("from api", false), (response.Text, response.IsLocal));
    }

    [Fact]
    public async Task Call_refused_by_the_worker_goes_to_the_api()
    {
        var response = await CallAsync(_api, Failed(WorkerFailureKind.Limit));

        Assert.Equal("from api", response.Text);
        Assert.Same(Request, Assert.Single(_api.Requests));
    }

    [Fact]
    public async Task Call_that_failed_in_the_worker_never_reaches_the_api()
    {
        var failure = await Assert.ThrowsAsync<LlmException>(() => CallAsync(_api, Failed(WorkerFailureKind.Error)));

        Assert.Equal((false, true), (failure.IsFree, failure.IsLocal));
        Assert.Empty(_api.Requests);
    }

    [Fact]
    public async Task Call_refused_by_the_worker_without_the_api_is_a_free_local_failure()
    {
        var failure = await Assert.ThrowsAsync<LlmException>(() => CallAsync(api: null, Failed(WorkerFailureKind.Limit)));

        Assert.Equal(("reason", true, true), (failure.Message, failure.IsFree, failure.IsLocal));
        Assert.Equal(LlmUsage.Zero, failure.Usage);
    }

    [Theory]
    [InlineData(WorkerFailureKind.Limit)]
    [InlineData(WorkerFailureKind.Stopped)]
    public async Task Input_the_worker_answered_unusably_is_not_retried_by_the_api(WorkerFailureKind retryFailure)
    {
        _hub.Touch();
        var call = StructuredCall.RunAsync(new RoutedLlmClient(_hub, _api), Request, r => r.Text, maxAttempts: 2, Ct);
        var unusable = new WorkerResult(new LlmResponse("max_tokens", "", LlmUsage.Zero, []));

        foreach (var result in new[] { unusable, Failed(retryFailure) })
        {
            var job = Assert.Single(await _hub.ClaimAsync(1, TimeSpan.FromSeconds(20), Ct));
            Assert.True(_hub.Complete(job.Id, result));
        }

        var outcome = await call;
        Assert.Empty(_api.Requests);
        // Counted as local work: the first attempt did run, even though it reported no usage.
        Assert.Equal((true, false, true), (outcome.IsApiFailure, outcome.IsFree, outcome.IsLocal));
    }
}
