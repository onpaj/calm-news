using System.Text.Json;
using CalmNews.Core.Llm;

namespace CalmNews.Tests.Llm;

public class StructuredCallTests
{
    private static readonly LlmRequest Request = new("model", "low", 100, "system", "user", []);

    private static LlmResponse Reply(string text, bool isLocal) => new("end_turn", text, LlmUsage.Zero, [], isLocal);

    private static Task<LlmOutcome<string>> Run(ILlmClient llm) =>
        StructuredCall.RunAsync(
            llm, Request, r => r.Text == "bad" ? throw new JsonException("x") : r.Text, maxAttempts: 2,
            TestContext.Current.CancellationToken);

    [Fact]
    public async Task All_attempts_local_make_a_local_outcome()
    {
        var outcome = await Run(new FakeLlm(Reply("bad", isLocal: true), Reply("ok", isLocal: true)));

        Assert.True(outcome.IsLocal);
        Assert.Equal("ok", outcome.Value);
    }

    [Fact]
    public async Task One_paid_attempt_makes_the_outcome_paid()
    {
        var outcome = await Run(new FakeLlm(Reply("bad", isLocal: true), Reply("ok", isLocal: false)));

        Assert.False(outcome.IsLocal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Failure_keeps_its_origin(bool isLocal)
    {
        var outcome = await Run(new FailingLlm(new LlmException("down", LlmUsage.Zero, null, isFree: true, isLocal)));

        Assert.True(outcome.IsApiFailure);
        Assert.True(outcome.IsFree);
        Assert.Equal(isLocal, outcome.IsLocal);
    }

    private sealed class FailingLlm(LlmException failure) : ILlmClient
    {
        public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct) => throw failure;
    }
}
