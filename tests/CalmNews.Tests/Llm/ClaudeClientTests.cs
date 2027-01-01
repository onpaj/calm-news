using System.Net;
using System.Text.Json.Nodes;
using CalmNews.Core.Llm;
using CalmNews.Infrastructure.Llm;

namespace CalmNews.Tests.Llm;

public class ClaudeClientTests
{
    private static readonly LlmRequest Request =
        new("claude-haiku-5-5", "low", 4096, "systém", "uživatel", new JsonObject { ["type"] = "object" });

    private static ClaudeClient Client(StubHttp http) =>
        new(new HttpClient(http) { BaseAddress = new Uri("https://api.anthropic.com/") }, "test-key");

    private static string Reply(string stopReason, string content, int input = 10, int output = 5, int searches = 0) =>
        new JsonObject
        {
            ["stop_reason"] = stopReason,
            ["content"] = JsonNode.Parse(content),
            ["usage"] = new JsonObject
            {
                ["input_tokens"] = input,
                ["cache_read_input_tokens"] = 1,
                ["output_tokens"] = output,
                ["server_tool_use"] = new JsonObject { ["web_search_requests"] = searches },
            },
        }.ToJsonString();

    [Fact]
    public async Task Sends_schema_and_effort_and_reads_last_text_block()
    {
        var http = new StubHttp((HttpStatusCode.OK,
            Reply("end_turn", """[{"type":"thinking","thinking":"x"},{"type":"text","text":"hledám"},{"type":"text","text":"{\"a\":1}"}]""")));

        var response = await Client(http).CompleteAsync(Request, TestContext.Current.CancellationToken);

        Assert.Equal("""{"a":1}""", response.Text);
        Assert.Equal(new LlmUsage(11, 5, 0), response.Usage);
        var (message, body) = Assert.Single(http.Requests);
        Assert.Equal("test-key", Assert.Single(message.Headers.GetValues("x-api-key")));
        Assert.Equal("2026-10-21", Assert.Single(message.Headers.GetValues("anthropic-version")));
        var json = JsonNode.Parse(body)!;
        Assert.Equal("low", (string?)json["output_config"]!["effort"]);
        Assert.Equal("json_schema", (string?)json["output_config"]!["format"]!["type"]);
        Assert.Null(json["tools"]);
    }

    [Fact]
    public async Task Resends_paused_turn_unchanged_and_sums_usage_and_search_urls()
    {
        const string paused = """[{"type":"server_tool_use","id":"s1","name":"web_search","input":{"query":"q"}},{"type":"web_search_tool_result","tool_use_id":"s1","content":[{"type":"web_search_result","url":"https://urad.cz/tz","title":"TZ","encrypted_content":"abc"}]}]""";
        const string final = """[{"type":"web_search_tool_result","tool_use_id":"s2","content":{"type":"web_search_tool_result_error","error_code":"max_uses_exceeded"}},{"type":"text","text":"{}"}]""";
        var http = new StubHttp(
            (HttpStatusCode.OK, Reply("pause_turn", paused, searches: 1)),
            (HttpStatusCode.OK, Reply("end_turn", final, searches: 2)));

        var response = await Client(http).CompleteAsync(Request with { MaxSearches = 5 }, TestContext.Current.CancellationToken);

        Assert.Equal("end_turn", response.StopReason);
        Assert.Equal(new LlmUsage(22, 10, 3), response.Usage);
        Assert.Equal(["https://urad.cz/tz"], response.SearchResultUrls);
        var second = JsonNode.Parse(http.Requests[1].Body)!;
        Assert.Equal(5, (int)second["tools"]![0]!["max_uses"]!);
        Assert.Equal("assistant", (string?)second["messages"]![1]!["role"]);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(paused), second["messages"]![1]!["content"]));
    }

    [Fact]
    public async Task Gives_up_when_the_turn_never_stops_pausing()
    {
        var http = new StubHttp(Enumerable.Repeat((HttpStatusCode.OK, Reply("pause_turn", "[]")), 20).ToArray());

        var response = await Client(http).CompleteAsync(Request, TestContext.Current.CancellationToken);

        Assert.Equal("pause_turn", response.StopReason);
        Assert.True(http.Requests.Count < 20);
    }

    [Fact]
    public async Task Error_after_a_paused_turn_keeps_what_was_already_spent()
    {
        var http = new StubHttp(
            (HttpStatusCode.OK, Reply("pause_turn", "[]", searches: 2)),
            (HttpStatusCode.InternalServerError, "x"));

        var error = await Assert.ThrowsAsync<LlmException>(
            () => Client(http).CompleteAsync(Request, TestContext.Current.CancellationToken));

        Assert.Equal(new LlmUsage(11, 5, 2), error.Usage);
    }

    [Fact]
    public async Task Refused_request_is_free_but_one_with_earlier_spending_is_not()
    {
        var refused = await Assert.ThrowsAsync<LlmException>(() => Client(new StubHttp((HttpStatusCode.Unauthorized, "x")))
            .CompleteAsync(Request, TestContext.Current.CancellationToken));
        var later = await Assert.ThrowsAsync<LlmException>(() => Client(new StubHttp(
            (HttpStatusCode.OK, Reply("pause_turn", "[]", searches: 2)), (HttpStatusCode.Unauthorized, "x")))
            .CompleteAsync(Request, TestContext.Current.CancellationToken));

        Assert.True(refused.IsFree);
        Assert.False(later.IsFree);
    }

    [Fact]
    public async Task Http_error_carries_status_and_api_message()
    {
        var http = new StubHttp((HttpStatusCode.BadRequest, """{"error":{"type":"invalid_request_error","message":"bad schema"}}"""));

        var error = await Assert.ThrowsAsync<LlmException>(
            () => Client(http).CompleteAsync(Request, TestContext.Current.CancellationToken));

        Assert.Contains("400", error.Message);
        Assert.Contains("bad schema", error.Message);
    }
}
