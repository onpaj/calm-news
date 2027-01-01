using CalmNews.Core;
using CalmNews.Core.Llm;

namespace CalmNews.Tests.Llm;

public class WorkerContractTests
{
    private static readonly LlmRequest Request = new(
        "model", "low", 100, "Jsi editor.", "Vláda schválila rozpočet", Schema.Object(("shrnutí", Schema.Text("Česky"))));

    [Fact]
    public void Survives_the_trip_through_json()
    {
        AssertRoundTrip(new WorkerJob(Guid.NewGuid(), Request));
        AssertRoundTrip(new WorkerResult(
            new LlmResponse("end_turn", "Žluťoučký kůň", new LlmUsage(1, 2, 3), ["https://urad.cz/tz"], IsLocal: true)));
        AssertRoundTrip(new WorkerResult(Failure: new WorkerFailure(WorkerFailureKind.Limit, "x", TestData.Day)));
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(3, 10)]
    public void Only_a_request_with_web_search_gets_the_review_timeout(int maxSearches, int minutes) =>
        Assert.Equal(TimeSpan.FromMinutes(minutes), WorkerLimits.TimeoutFor(Request with { MaxSearches = maxSearches }));

    // Serialized strings are compared because records holding JsonObject and lists compare by reference.
    private static void AssertRoundTrip<T>(T value)
    {
        var json = CoreJson.Serialize(value);

        Assert.Equal(json, CoreJson.Serialize(CoreJson.Parse<T>(json)));
    }
}
