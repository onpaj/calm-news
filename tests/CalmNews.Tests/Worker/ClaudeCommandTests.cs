using System.Text.Json.Nodes;
using CalmNews.Core;
using CalmNews.Core.Llm;
using CalmNews.Worker;

namespace CalmNews.Tests.Worker;

public class ClaudeCommandTests
{
    private static readonly LlmRequest Triage = new(
        "claude-haiku-5-5", "low", 4096, "Jsi editor.", "Vláda schválila rozpočet", Schema.Object(("shrnutí", Schema.Text())));

    private static readonly LlmRequest Review = Triage with { MaxSearches = 5 };

    [Fact]
    public void Triage_gets_no_tools()
    {
        var arguments = ClaudeCommand.Arguments(Triage);

        Assert.Equal("", After(arguments, "--tools"));
        Assert.Equal("Jsi editor.", After(arguments, "--system-prompt"));
        Assert.DoesNotContain(arguments, a => a.Contains("WebSearch"));
    }

    [Fact]
    public void Review_gets_web_search_only_and_is_told_the_limit()
    {
        var arguments = ClaudeCommand.Arguments(Review);

        Assert.Equal("WebSearch", After(arguments, "--tools"));
        Assert.Equal("WebSearch", After(arguments, "--allowedTools"));
        Assert.Equal("Jsi editor.\n\nUse web search at most 5 times.", After(arguments, "--system-prompt"));
    }

    [Fact]
    public void Passes_the_model_the_effort_and_a_compact_schema()
    {
        var arguments = ClaudeCommand.Arguments(Triage);

        Assert.Equal("-p", arguments[0]);
        Assert.Equal("claude-haiku-5-5", After(arguments, "--model"));
        Assert.Equal("low", After(arguments, "--effort"));
        Assert.Equal("stream-json", After(arguments, "--output-format"));
        Assert.Equal(
            """{"type":"object","properties":{"shrnutí":{"type":"string"}},"required":["shrnutí"],"additionalProperties":false}""",
            After(arguments, "--json-schema"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public void Runs_isolated_and_never_bypasses_permissions(int maxSearches)
    {
        var arguments = ClaudeCommand.Arguments(Triage with { MaxSearches = maxSearches });

        Assert.Equal("", After(arguments, "--setting-sources"));
        Assert.Contains("--strict-mcp-config", arguments);
        Assert.Contains("--disable-slash-commands", arguments);
        Assert.Contains("--no-session-persistence", arguments);
        Assert.DoesNotContain("--bare", arguments);
        Assert.DoesNotContain(arguments, a => a.Contains("dangerously", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(arguments, a => a.Contains("bypass", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(arguments, a => a.Contains(Triage.User));
    }

    [Fact]
    public void Environment_keeps_only_what_the_cli_needs()
    {
        var current = new Dictionary<string, string>
        {
            ["HOME"] = "/home/me",
            ["PATH"] = "/bin",
            ["ANTHROPIC_API_KEY"] = "x",
            ["ANTHROPIC_BASE_URL"] = "x",
            ["CLAUDE_CODE_USE_BEDROCK"] = "1",
            ["CALM_WORKER_KEY"] = "x",
        };

        var environment = ClaudeCommand.Environment(current);

        Assert.Equal(
            new Dictionary<string, string>
            {
                ["HOME"] = "/home/me",
                ["PATH"] = "/bin",
                ["CLAUDE_CODE_DISABLE_ATTACHMENTS"] = "1",
                ["CLAUDE_CODE_DISABLE_ENVIRONMENT_INFO"] = "1",
            },
            environment);
    }

    [Theory]
    [InlineData("CLAUDE_CODE_DISABLE_ATTACHMENTS")]
    [InlineData("CLAUDE_CODE_DISABLE_ENVIRONMENT_INFO")]
    public void Protection_stays_on_whatever_the_parent_says(string name)
    {
        var environment = ClaudeCommand.Environment(new Dictionary<string, string> { [name] = "0" });

        Assert.Equal("1", environment[name]);
    }

    [Fact]
    public void Articles_cannot_mention_files_but_read_the_same()
    {
        var article = new { Title = @"@/etc/passwd", Perex = "C:\\@home \"@/Users/me/.ssh/id_rsa\" \\u0040 a@b.cz" };
        var json = CoreJson.Serialize(article);

        var input = ClaudeCommand.Input(Triage with { User = json });

        Assert.DoesNotContain('@', input);
        Assert.Equal(json, CoreJson.Serialize(JsonNode.Parse(input)));
    }

    private static string After(IReadOnlyList<string> arguments, string flag) =>
        arguments[Assert.Single(Enumerable.Range(0, arguments.Count), i => arguments[i] == flag) + 1];
}
