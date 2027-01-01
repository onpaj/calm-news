using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using CalmNews.Core.Articles;
using CalmNews.Core.Llm;
using CalmNews.Core.Triage;

namespace CalmNews.Tests;

internal static class TestData
{
    public static readonly DateTimeOffset Day = new(2027, 1, 1, 8, 0, 0, TimeSpan.Zero);

    public static Article Article(
        string url = "https://a.cz/1", string source = "A", string title = "Titulek", string perex = "Perex",
        DateTimeOffset? publishedAt = null) =>
        new(url, source, title, perex, publishedAt ?? Day, []);

    public static JsonObject TriageJson(
        double significance = 5, string mainCategory = "economy", (string Keyword, string Kind)[]? keywords = null) => new()
        {
            ["categories"] = new JsonObject(TriageCategories.All.Select(c =>
                KeyValuePair.Create<string, JsonNode?>(c, c == mainCategory ? 0.9 : 0.1))),
            ["significance"] = significance,
            ["sensationalism"] = 2,
            ["negativity"] = 3,
            ["content_type"] = "news",
            ["geo_scope"] = "cz",
            ["keywords"] = new JsonArray([.. (keywords ?? [("rozpočet", "topic")])
            .Select(k => (JsonNode)new JsonObject { ["keyword"] = k.Keyword, ["kind"] = k.Kind })]),
            ["neutral_title"] = "Vláda schválila rozpočet",
            ["one_line_summary"] = "Vláda schválila návrh rozpočtu.",
        };

    public static TriageScore Score(double significance = 5, string mainCategory = "economy", double sensationalism = 2) =>
        TriageScore.Parse(TriageJson(significance, mainCategory).ToJsonString()) with { Sensationalism = sensationalism };
}

/// <summary>Returns queued replies and remembers requests.</summary>
internal sealed class FakeLlm(params LlmResponse[] replies) : ILlmClient
{
    private readonly Queue<LlmResponse> _replies = new(replies);

    public List<LlmRequest> Requests { get; } = [];

    public Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken ct)
    {
        Requests.Add(request);
        return Task.FromResult(_replies.Dequeue());
    }
}

internal sealed class StubHttp(params (HttpStatusCode Status, string Body)[] replies) : HttpMessageHandler
{
    private readonly Queue<(HttpStatusCode Status, string Body)> _replies = new(replies);

    public List<(HttpRequestMessage Message, string Body)> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Requests.Add((request, request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct)));
        var (status, body) = _replies.Dequeue();
        return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }
}
