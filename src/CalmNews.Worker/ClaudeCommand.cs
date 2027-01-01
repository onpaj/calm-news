using CalmNews.Core;
using CalmNews.Core.Llm;

namespace CalmNews.Worker;

/// <summary>
/// How the CLI is started. The prompts hold text from the internet, so the process gets no tools beyond web search,
/// none of the owner's settings and none of the worker's secrets.
/// </summary>
public static class ClaudeCommand
{
    private const string WebSearch = "WebSearch";

    // Variables such as ANTHROPIC_API_KEY would move the work from the subscription to a paid account.
    private static readonly IReadOnlyList<string> AllowedVariables =
        ["HOME", "PATH", "USER", "LOGNAME", "SHELL", "TMPDIR", "LANG", "LC_ALL", "CLAUDE_CONFIG_DIR"];

    /// <summary>The user text is missing on purpose: it belongs to the standard input.</summary>
    public static IReadOnlyList<string> Arguments(LlmRequest request)
    {
        var hasSearch = request.MaxSearches > 0;
        var system = hasSearch
            ? $"{request.System}\n\nUse web search at most {request.MaxSearches} times."
            : request.System;
        IReadOnlyList<string> tools = hasSearch ? ["--tools", WebSearch, "--allowedTools", WebSearch] : ["--tools", ""];

        // Not --bare: it skips the login stored in the keychain.
        return
        [
            "-p",
            "--model", request.Model,
            "--effort", request.Effort,
            "--setting-sources", "",
            "--strict-mcp-config",
            "--disable-slash-commands",
            "--no-session-persistence",
            "--output-format", "stream-json",
            "--verbose",
            "--json-schema", request.Schema.ToJsonString(CoreJson.Options),
            "--system-prompt", system,
            .. tools,
        ];
    }

    public static IReadOnlyDictionary<string, string> Environment(IReadOnlyDictionary<string, string> current) =>
        current.Where(v => AllowedVariables.Contains(v.Key)).ToDictionary(v => v.Key, v => v.Value);
}
