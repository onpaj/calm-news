using System.Text.Json.Nodes;
using CalmNews.Core;
using CalmNews.Core.Llm;
using CalmNews.Worker;

namespace CalmNews.Tests.Worker;

public class ClaudeStreamTests
{
    private const string WorkDone = """{"claude-haiku-5-5":{"inputTokens":10,"outputTokens":5}}""";
    private const string Rejected = """{"type":"rate_limit_event","rate_limit_info":{"status":"rejected","resetsAt":1799092800}}""";
    private const string Success = """{"type":"result","is_error":false,"structured_output":{"a":1},"modelUsage":{}}""";
    private const string Unstructured = $$"""{"type":"result","is_error":false,"result":"the answer","modelUsage":{{WorkDone}}}""";
    private const string NoAnswer = "The CLI gave no structured answer.";
    private const string PaidUsage = "The subscription is using paid extra usage.";
    private const string Search = """{"type":"assistant","message":{"content":[{"type":"tool_use","name":"WebSearch"}]}}""";

    private static readonly PrivateText Private = new("jana.testova@example.com", "/Users/jana");
    private static readonly LlmRequest Triage = new("claude-haiku-5-5", "low", 4096, "s", "u", Schema.Object());
    private static readonly LlmRequest Review = Triage with { MaxSearches = 1 };

    [Fact]
    public void Reads_the_answer_and_counts_cached_input()
    {
        var response = Answer(ClaudeStream.Read(Fixture("plain"), Triage, "", Private));

        var answer = JsonNode.Parse(response.Text)!;
        Assert.Equal("4 %", (string?)answer["rate"]);
        Assert.Equal("https://cnb.cz/en/", (string?)answer["url"]);
        Assert.Equal("end_turn", response.StopReason);
        Assert.Equal(new LlmUsage(1126, 85, 0), response.Usage);
        Assert.Empty(response.SearchResultUrls);
    }

    [Fact]
    public void Reads_the_urls_and_the_usage_of_a_search()
    {
        var response = Answer(ClaudeStream.Read(Fixture("search"), Review, "", Private));

        Assert.Equal(new LlmUsage(17575, 1172, 1), response.Usage);
        Assert.Equal(
            [
                "https://www.cnb.cz/en/monetary-policy/instruments/index.html",
                "https://www.cnb.cz/en/monetary-policy/instruments/",
                "https://www.cnb.cz/en/faq/How-has-the-CNB-two-week-repo-rate-changed-over-time/",
            ],
            response.SearchResultUrls);
    }

    [Fact]
    public void Sums_the_usage_of_all_models()
    {
        var response = Answer(Read("""
            {"type":"result","is_error":false,"structured_output":{},"modelUsage":{
              "a":{"inputTokens":1,"cacheReadInputTokens":2,"cacheCreationInputTokens":4,"outputTokens":8,"webSearchRequests":1},
              "b":{"inputTokens":10,"outputTokens":20,"webSearchRequests":2}}}
            """));

        Assert.Equal(new LlmUsage(17, 28, 3), response.Usage);
    }

    [Fact]
    public void Lists_a_url_found_twice_only_once()
    {
        const string found = """{"type":"user","tool_use_result":{"results":[{"content":[{"url":"https://urad.cz/tz"}]}]}}""";

        Assert.Equal(["https://urad.cz/tz"], Answer(Read(found, found, Success)).SearchResultUrls);
    }

    [Theory]
    [InlineData("\"Web search failed\"")]
    [InlineData("""{"results":"none"}""")]
    [InlineData("""{"results":["none",{"content":"none"},{"content":["none",{"title":"x"}]}]}""")]
    public void Text_in_place_of_search_results_gives_no_urls(string toolResult)
    {
        var response = Answer(Read($$"""{"type":"user","tool_use_result":{{toolResult}}}""", Success));

        Assert.Equal("""{"a":1}""", response.Text);
        Assert.Empty(response.SearchResultUrls);
    }

    [Fact]
    public void Unknown_model_is_a_limit()
    {
        var failure = Failure(ClaudeStream.Read(Fixture("bad-model"), Triage, "", Private));

        Assert.Equal(WorkerFailureKind.Limit, failure.Kind);
        Assert.Null(failure.RetryAt);
        Assert.Contains("no-such-model", failure.Message);
    }

    [Fact]
    public void Missing_login_stops_the_worker()
    {
        var error = Assert.Throws<UnsafeCliException>(() => ClaudeStream.Read(Fixture("not-logged-in"), Triage, "", Private));

        Assert.Contains("/login", error.Message);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    public void Refused_login_stops_the_worker(int status) =>
        Assert.Throws<UnsafeCliException>(() => Read(Rejected, Failed(WorkDone, status)));

    [Theory]
    [InlineData("{}", 400)]
    [InlineData("{}", 413)]
    [InlineData(WorkDone, null)]
    [InlineData(WorkDone, 500)]
    public void Failure_that_may_come_from_the_input_is_an_error(string modelUsage, int? status) =>
        Assert.Equal(new WorkerFailure(WorkerFailureKind.Error, "reason"), Failure(Read(Failed(modelUsage, status))));

    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    public void Failure_before_any_work_is_a_limit(string modelUsage) =>
        Assert.Equal(new WorkerFailure(WorkerFailureKind.Limit, "reason"), Failure(Read(Failed(modelUsage, 529))));

    [Fact]
    public void Reached_limit_says_when_to_retry() =>
        Assert.Equal(
            new WorkerFailure(WorkerFailureKind.Limit, "reason", DateTimeOffset.FromUnixTimeSeconds(1799092800)),
            Failure(Read(Rejected, Failed(WorkDone))));

    [Fact]
    public void Limit_without_a_usable_time_has_no_retry_time() =>
        Assert.Equal(
            new WorkerFailure(WorkerFailureKind.Limit, "reason"),
            Failure(Read(
                """{"type":"rate_limit_event","rate_limit_info":{"status":"rejected","resetsAt":1799092800000}}""",
                Failed(WorkDone))));

    [Fact]
    public void Announced_limit_is_not_a_reached_one() =>
        Assert.Equal(WorkerFailureKind.Error, Failure(Read(Rejected, Rejected.Replace("rejected", "allowed_warning"), Failed(WorkDone))).Kind);

    [Fact]
    public void Status_429_is_a_limit() =>
        Assert.Equal(new WorkerFailure(WorkerFailureKind.Limit, "reason"), Failure(Read(Failed(WorkDone, 429))));

    [Theory]
    [InlineData("allowed")]
    [InlineData("allowed_warning")]
    public void Status_429_does_not_wait_for_the_reset_of_a_limit_that_is_not_reached(string status) =>
        Assert.Equal(
            new WorkerFailure(WorkerFailureKind.Limit, "reason"),
            Failure(Read(Rejected.Replace("rejected", status), Failed(WorkDone, 429))));

    [Fact]
    public void Answer_counts_even_when_it_used_up_the_limit() =>
        Assert.Equal("""{"a":1}""", Answer(Read(Rejected, Success)).Text);

    [Theory]
    [InlineData("allowed")]
    [InlineData("allowed_warning")]
    [InlineData("rejected")]
    public void Paid_extra_usage_is_a_limit_even_after_a_success(string status) =>
        Assert.Equal(
            new WorkerFailure(WorkerFailureKind.Limit, PaidUsage, DateTimeOffset.FromUnixTimeSeconds(1799092800)),
            Failure(Read(Overage(status), Success)));

    [Fact]
    public void Paid_extra_usage_is_a_limit_after_a_failure() =>
        Assert.Equal(
            new WorkerFailure(WorkerFailureKind.Limit, PaidUsage, DateTimeOffset.FromUnixTimeSeconds(1799092800)),
            Failure(Read(Overage("allowed"), Failed(WorkDone))));

    [Fact]
    public void Paid_extra_usage_without_a_time_has_no_retry_time() =>
        Assert.Equal(
            new WorkerFailure(WorkerFailureKind.Limit, PaidUsage),
            Failure(Read("""{"type":"rate_limit_event","rate_limit_info":{"status":"allowed","isUsingOverage":true}}""", Success)));

    [Fact]
    public void Success_without_paid_extra_usage_is_an_answer() =>
        Assert.Equal("""{"a":1}""", Answer(Read(Overage("allowed").Replace("true", "false"), Success)).Text);

    [Fact]
    public void Only_the_last_event_decides_about_paid_extra_usage() =>
        Assert.NotNull(Read(Overage("allowed"), Overage("allowed").Replace("true", "false"), Success).Response);

    [Fact]
    public void Refused_login_stops_the_worker_even_with_paid_extra_usage() =>
        Assert.Throws<UnsafeCliException>(() => Read(Overage("allowed"), Failed(WorkDone, 401)));

    [Fact]
    public void Success_without_structured_output_is_an_error() =>
        Assert.Equal(new WorkerFailure(WorkerFailureKind.Error, NoAnswer), Failure(Read(Unstructured)));

    [Fact]
    public void Limit_does_not_quote_the_answer() =>
        Assert.Equal(
            new WorkerFailure(WorkerFailureKind.Limit, NoAnswer, DateTimeOffset.FromUnixTimeSeconds(1799092800)),
            Failure(Read(Rejected, Unstructured)));

    [Fact]
    public void Searching_far_over_the_limit_is_an_error()
    {
        Assert.NotNull(Read(Search, Search, Success).Response);
        Assert.Equal(WorkerFailureKind.Error, Failure(Read(Search, Search, Search, Success)).Kind);
    }

    [Fact]
    public void No_result_is_a_limit_explained_by_the_error_output() =>
        Assert.Equal(new WorkerFailure(WorkerFailureKind.Limit, "no such option"), Failure(ClaudeStream.Read([], Triage, "no such option", Private)));

    [Theory]
    [InlineData("""{"type":"result","is_error":false,"structured_output":{"a":"x\ud83d"},"modelUsage":{}}""")]
    [InlineData("""{"type":"result","is_error":true,"is_error":false,"structured_output":{"a":1},"modelUsage":{}}""")]
    [InlineData("""{"type":"result","is_error":false,"structured_output":{"a":1,"a":2},"modelUsage":{}}""")]
    [InlineData("""{"type":"result","result":"\ud83d"}""")]
    public void Unreadable_result_is_an_error(string result) =>
        Assert.Equal(
            new WorkerFailure(WorkerFailureKind.Error, "The result of the CLI cannot be read."), Failure(Read(result)));

    [Theory]
    [InlineData("{}", WorkerFailureKind.Limit)]
    [InlineData(WorkDone, WorkerFailureKind.Error)]
    public void Readable_result_without_is_error_is_an_ordinary_failure(string modelUsage, WorkerFailureKind kind) =>
        Assert.Equal(
            new WorkerFailure(kind, NoAnswer),
            Failure(Read($$"""{"type":"result","result":"the answer","structured_output":{"a":1},"modelUsage":{{modelUsage}}}""")));

    [Fact]
    public void Unreadable_url_is_skipped_and_the_others_stay()
    {
        const string found = """{"type":"user","tool_use_result":{"results":[{"content":[{"url":"https://x.cz/\ud83d"},{"url":"https://urad.cz/tz"}]}]}}""";

        Assert.Equal(["https://urad.cz/tz"], Answer(Read(found, Success)).SearchResultUrls);
    }

    [Theory]
    [InlineData("""{"type":"system","subtype":"status","subtype":"x","text":"\ud83d"}""")]
    [InlineData("""{"type":"\ud83d"}""")]
    [InlineData("""{"type":"user","\ud83d":1}""")]
    [InlineData("""{"type":"assistant","message":{"content":[{"type":"text","text":"\ud83d"}]}}""")]
    public void Other_unreadable_messages_do_not_matter(string message) =>
        Assert.Equal("""{"a":1}""", Answer(Read(message, Success)).Text);

    [Fact]
    public void Searches_in_an_unreadable_message_still_count()
    {
        var search = Search.Replace("\"name\"", "\"input\":\"\\ud83d\",\"name\"");

        Assert.Equal(WorkerFailureKind.Error, Failure(Read(search, search, search, Success)).Kind);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1]")]
    public void Lines_that_are_no_messages_are_ignored(string line) => Assert.Null(ClaudeMessage.Parse(line));

    [Theory]
    [InlineData("Píše jana.testova@example.com")]
    [InlineData(@"Píše jana.testova\u0040example.com")]
    [InlineData("Soubor je v /Users/jana/Documents")]
    public void Answer_with_private_text_is_an_error_that_does_not_repeat_it(string text) =>
        Assert.Equal(
            new WorkerFailure(WorkerFailureKind.Error, "The answer contains private data of the owner."),
            Failure(Read($$$"""{"type":"result","is_error":false,"structured_output":{"a":[{"b":"{{{text}}}"}]},"modelUsage":{}}""")));

    [Fact]
    public void Found_url_with_private_text_is_left_out()
    {
        const string found = """
            {"type":"user","tool_use_result":{"results":[{"content":[
              {"url":"https://x.cz/?q=jana.testova%40example.com"},{"url":"https://urad.cz/tz"}]}]}}
            """;

        Assert.Equal(["https://urad.cz/tz"], Answer(Read(found, Success)).SearchResultUrls);
    }

    [Fact]
    public void Private_text_is_hidden_in_the_reason_of_a_failure() =>
        Assert.Equal(
            "No access for [private] in [private]/.claude",
            Failure(Read(Failed(WorkDone).Replace("reason", "No access for Jana.Testova@example.com in /Users/jana/.claude"))).Message);

    [Fact]
    public void Private_text_is_hidden_in_the_reason_for_stopping()
    {
        var failed = Failed(WorkDone, 401).Replace("reason", "jana.testova@example.com has no access");

        Assert.Equal("[private] has no access", Assert.Throws<UnsafeCliException>(() => Read(failed)).Message);
    }

    [Fact]
    public void Private_text_is_hidden_before_a_long_message_is_cut()
    {
        var message = Failure(ClaudeStream.Read([], Triage, new string('x', 490) + " jana.testova@example.com", Private)).Message;

        Assert.DoesNotContain("jana", message);
    }

    [Fact]
    public void Long_messages_are_cut() =>
        Assert.Equal(500, Failure(ClaudeStream.Read([], Triage, new string('x', 501), Private)).Message.Length);

    [Theory]
    [InlineData("plain")]
    [InlineData("search")]
    public void Real_init_messages_are_accepted(string fixture) => ClaudeStream.CheckInit(Fixture(fixture)[0]);

    [Theory]
    [InlineData("""{"apiKeySource":"ANTHROPIC_API_KEY","tools":["StructuredOutput"],"mcp_servers":[]}""")]
    [InlineData("""{"apiKeySource":"none","tools":["StructuredOutput","Bash"],"mcp_servers":[]}""")]
    [InlineData("""{"apiKeySource":"none","tools":[],"mcp_servers":[{"name":"files"}]}""")]
    [InlineData("""{"tools":[],"mcp_servers":[]}""")]
    [InlineData("""{"apiKeySource":"none","mcp_servers":[]}""")]
    [InlineData("""{"apiKeySource":"none","tools":[{"name":"Bash"}],"mcp_servers":[]}""")]
    [InlineData("""{"apiKeySource":"none","tools":[]}""")]
    [InlineData("""{"type":"system","subtype":"init","apiKeySource":"none","tools":["\ud83d"],"mcp_servers":[]}""")]
    [InlineData("""{"type":"system","subtype":"init","apiKeySource":"none","tools":[],"mcp_servers":[],"cwd":"\ud83d"}""")]
    [InlineData("""{"type":"system","subtype":"init","apiKeySource":"x","apiKeySource":"none","tools":[],"mcp_servers":[]}""")]
    public void Init_that_is_not_certainly_safe_is_refused(string init) =>
        Assert.Throws<UnsafeCliException>(() => ClaudeStream.CheckInit(ClaudeMessage.Parse(init)!));

    private static string Overage(string status) =>
        $$$"""{"type":"rate_limit_event","rate_limit_info":{"status":"{{{status}}}","resetsAt":1799092800,"isUsingOverage":true}}""";

    private static string Failed(string modelUsage, int? status = null) =>
        $$"""{"type":"result","is_error":true,"api_error_status":{{status?.ToString() ?? "null"}},"result":"reason","modelUsage":{{modelUsage}}}""";

    private static WorkerResult Read(params string[] messages) =>
        ClaudeStream.Read([.. messages.Select(m => ClaudeMessage.Parse(m)!)], Review, "", Private);

    private static LlmResponse Answer(WorkerResult result)
    {
        Assert.Null(result.Failure);
        return Assert.IsType<LlmResponse>(result.Response);
    }

    private static WorkerFailure Failure(WorkerResult result)
    {
        Assert.Null(result.Response);
        return Assert.IsType<WorkerFailure>(result.Failure);
    }

    private static IReadOnlyList<JsonNode> Fixture(string name) =>
        [.. File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Worker", "Fixtures", name + ".jsonl")).Select(l => ClaudeMessage.Parse(l)!)];
}
