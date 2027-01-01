using System.Text.Json.Nodes;
using CalmNews.Core.Llm;
using CalmNews.Core.Review;

namespace CalmNews.Tests.Review;

public class ReviewerTests
{
    internal static JsonObject ReviewJson(string[] sources, string? primary) => new()
    {
        ["verdict"] = "single_source",
        ["neutral_title"] = "Titulek",
        ["summary"] = "Shrnutí.",
        ["claims"] = new JsonArray(new JsonObject
        {
            ["text"] = "Tvrzení",
            ["status"] = "reported",
            ["sources"] = new JsonArray(sources.Select(s => (JsonNode)s).ToArray()),
        }),
        ["primary_source_url"] = primary,
        ["hype_score"] = 3,
        ["context"] = "Kontext",
        ["unknowns"] = "Nic",
        ["confidence"] = "medium",
        ["sources"] = new JsonArray(sources.Select(s => (JsonNode)s).ToArray()),
    };

    private static Task<LlmOutcome<EventReview>> Review(JsonObject json, FakeLlm? llm = null) =>
        new Reviewer(llm ?? new FakeLlm(new LlmResponse("end_turn", json.ToJsonString(), new LlmUsage(1, 1, 1), ["https://urad.cz/tz"])),
                new ModelSettings("m", "medium"))
            .ReviewAsync([TestData.Article("https://a.cz/1")], new Dictionary<string, string>(), TestContext.Current.CancellationToken);

    [Fact]
    public async Task Keeps_only_links_from_search_results_or_event_articles()
    {
        var outcome = await Review(ReviewJson(
            ["https://a.cz/1?utm_source=x", "https://urad.cz/tz", "https://vymysleno.cz/x"], "https://vymysleno.cz/x"));

        var review = outcome.Value!;
        Assert.Equal(["https://a.cz/1", "https://urad.cz/tz"], review.Sources);
        Assert.Equal(["https://a.cz/1", "https://urad.cz/tz"], review.Claims[0].Sources);
        Assert.Null(review.PrimarySourceUrl);
        Assert.Equal(["https://vymysleno.cz/x"], review.DroppedUrls);
        Assert.Equal(Verdict.SingleSource, review.Verdict);
    }

    [Fact]
    public async Task Keeps_verified_primary_source()
    {
        var outcome = await Review(ReviewJson(["https://a.cz/1"], "https://urad.cz/tz"));

        Assert.Equal("https://urad.cz/tz", outcome.Value!.PrimarySourceUrl);
        Assert.Empty(outcome.Value.DroppedUrls);
    }

    [Fact]
    public async Task Limits_searches_and_does_not_silently_repeat_an_expensive_call()
    {
        var llm = new FakeLlm(new LlmResponse("max_tokens", "", new LlmUsage(1, 1, 1), []));

        var outcome = await Review([], llm);

        Assert.Contains("max_tokens", outcome.Error);
        Assert.Equal(5, Assert.Single(llm.Requests).MaxSearches);
    }
}
