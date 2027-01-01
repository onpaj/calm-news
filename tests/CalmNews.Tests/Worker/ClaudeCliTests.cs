using System.Diagnostics;
using System.Runtime.Versioning;
using CalmNews.Core;
using CalmNews.Core.Llm;
using CalmNews.Worker;

namespace CalmNews.Tests.Worker;

/// <summary>A shell script stands in for the CLI, which CI does not have.</summary>
[UnsupportedOSPlatform("windows")]
public sealed class ClaudeCliTests : IDisposable
{
    private const string Init = """{"type":"system","subtype":"init","apiKeySource":"none","tools":["StructuredOutput"],"mcp_servers":[]}""";
    private const string Assistant = """{"type":"assistant","message":{"content":[]}}""";
    private const string Result = """{"type":"result","is_error":false,"structured_output":{"a":1},"modelUsage":{}}""";

    private static readonly TimeSpan Prompt = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ShortTimeout = TimeSpan.FromSeconds(2);

    private static readonly LlmRequest Request = new("claude-haiku-5-5", "low", 4096, "Jsi editor.", "Ahoj", Schema.Object());

    private readonly string _directory = Directory.CreateTempSubdirectory("calm-worker-").FullName;

    public void Dispose()
    {
        foreach (var file in Directory.GetFiles(_directory, "*.pid"))
        {
            Running(file)?.Kill();
        }

        Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public async Task Check_runs_the_cli_without_the_secrets_of_the_worker()
    {
        const string name = "CALM_WORKER_KEY";
        Environment.SetEnvironmentVariable(name, "x");
        try
        {
            var cli = Cli("""[ "$*" = --version ] && [ -z "$CALM_WORKER_KEY" ]""");

            await cli.CheckAsync(TestContext.Current.CancellationToken);
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    [Fact]
    public async Task Missing_cli_is_a_setup_error()
    {
        var cli = new ClaudeCli(Path.Combine(_directory, "missing"), _directory);

        var error = await Assert.ThrowsAsync<WorkerSetupException>(() => cli.CheckAsync(TestContext.Current.CancellationToken));

        Assert.Equal("claude was not found on PATH", error.Message);
    }

    [Fact]
    public async Task Broken_cli_is_a_setup_error()
    {
        var cli = Cli("exit 3");

        var error = await Assert.ThrowsAsync<WorkerSetupException>(() => cli.CheckAsync(TestContext.Current.CancellationToken));

        Assert.Equal("claude --version failed with exit code 3", error.Message);
    }

    [Fact]
    public async Task Hanging_cli_is_a_setup_error_and_is_killed()
    {
        var cli = new ClaudeCli(Executable(["echo $$ > cli.pid", "exec sleep 30"]), _directory, ShortTimeout);

        var error = await Assert.ThrowsAsync<WorkerSetupException>(() => cli.CheckAsync(TestContext.Current.CancellationToken));

        Assert.Equal("claude --version did not finish within 2 s", error.Message);
        Assert.Null(Running(Path.Combine(_directory, "cli.pid")));
    }

    [Fact]
    public async Task Text_survives_the_way_in_and_out()
    {
        var cli = Cli(Print(Init), "text=$(cat)", Echo("$text"));

        var result = await cli.RunAsync(Request with { User = "Příliš žluťoučký kůň" }, TestContext.Current.CancellationToken);

        Assert.Equal("""{"a":"Příliš žluťoučký kůň"}""", result.Response?.Text);
    }

    [Fact]
    public async Task Arguments_arrive_unchanged_including_empty_ones()
    {
        var cli = Cli("""printf '%s\n' "$@" > arguments""", Print(Init), Print(Result));

        await cli.RunAsync(Request, TestContext.Current.CancellationToken);

        Assert.Equal(ClaudeCommand.Arguments(Request), await File.ReadAllLinesAsync(
            Path.Combine(_directory, "arguments"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Environment_of_the_worker_stays_out_of_the_process()
    {
        const string name = "CALM_NEWS_TEST_SECRET";
        Environment.SetEnvironmentVariable(name, "x");
        try
        {
            var cli = Cli(Print(Init), Echo("${CALM_NEWS_TEST_SECRET:-dropped}"));

            var result = await cli.RunAsync(Request, TestContext.Current.CancellationToken);

            Assert.Equal("""{"a":"dropped"}""", result.Response?.Text);
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    [Fact]
    public async Task Large_input_and_output_do_not_block_each_other()
    {
        var cli = Cli(
            Print(Init), "i=0", "while [ $i -lt 3000 ]; do", Print(new string('x', 100)), "i=$((i+1))", "done", "cat > /dev/null", Print(Result));

        var result = await cli.RunAsync(Request with { User = new string('u', 1_000_000) }, TestContext.Current.CancellationToken);

        Assert.NotNull(result.Response);
    }

    [Fact]
    public async Task Input_that_nobody_reads_does_not_hide_the_answer()
    {
        var cli = Cli(Print(Init), Print(Result));

        var result = await cli.RunAsync(Request with { User = new string('u', 1_000_000) }, TestContext.Current.CancellationToken);

        Assert.NotNull(result.Response);
    }

    [Fact]
    public async Task File_mentions_do_not_reach_the_process()
    {
        var cli = Cli("cat > input", Print(Init), Print(Result));

        await cli.RunAsync(
            Request with { User = """{"perex":"Více v @/etc/passwd"}""" }, TestContext.Current.CancellationToken);

        Assert.Equal("""{"perex":"Více v \u0040/etc/passwd"}""", await File.ReadAllTextAsync(
            Path.Combine(_directory, "input"), TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("""{"type":"system","subtype":"init","apiKeySource":"none","tools":["\ud83d"],"mcp_servers":[]}""")]
    [InlineData("""{"type":"system","subtype":"init","apiKeySource":"x","apiKeySource":"none","tools":[],"mcp_servers":[]}""")]
    public async Task Unreadable_setup_is_killed(string init)
    {
        var cli = Cli(Print(init), "sleep 30");

        await Assert.ThrowsAsync<UnsafeCliException>(() => cli.RunAsync(Request, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Failing_kill_does_not_hide_the_outcome()
    {
        var cli = new ClaudeCli(Executable([Print(Init), "sleep 30"]), _directory, ShortTimeout, process =>
        {
            process.Kill(entireProcessTree: true);
            throw new AggregateException("not permitted");
        });

        var result = await cli.RunAsync(Request, TestContext.Current.CancellationToken);

        Assert.Equal(WorkerFailureKind.Limit, result.Failure?.Kind);
    }

    [Fact]
    public async Task Endless_output_is_cut_off()
    {
        var cli = Cli(Print(Init), "cat /dev/zero");

        var result = await cli.RunAsync(Request, TestContext.Current.CancellationToken);

        Assert.Equal(WorkerFailureKind.Error, result.Failure?.Kind);
        Assert.Contains("output", result.Failure?.Message);
    }

    [Fact]
    public async Task Long_error_output_is_drained_and_its_beginning_kept()
    {
        var cli = Cli("echo first >&2", "head -c 1000000 /dev/zero >&2", "exit 1");

        var result = await cli.RunAsync(Request, TestContext.Current.CancellationToken);

        Assert.StartsWith("first", result.Failure?.Message);
    }

    [Fact]
    public async Task Silent_failure_reports_the_exit_code()
    {
        var result = await Cli("exit 7").RunAsync(Request, TestContext.Current.CancellationToken);

        Assert.Equal(WorkerFailureKind.Limit, result.Failure?.Kind);
        Assert.Contains("7", result.Failure?.Message);
    }

    [Fact]
    public async Task Wrong_setup_is_killed_at_once()
    {
        var cli = Cli(Print(Init.Replace("none", "ANTHROPIC_API_KEY")), "sleep 30");
        var clock = Stopwatch.StartNew();

        await Assert.ThrowsAsync<UnsafeCliException>(() => cli.RunAsync(Request, TestContext.Current.CancellationToken));

        Assert.True(clock.Elapsed < Prompt);
    }

    [Fact]
    public async Task Model_working_before_the_setup_was_checked_is_killed()
    {
        var cli = Cli(Print(Assistant), "sleep 30");

        await Assert.ThrowsAsync<UnsafeCliException>(() => cli.RunAsync(Request, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Cancelling_leaves_no_process_behind()
    {
        var cli = Cli(Print(Init), "echo $$ > shell.pid", "sleep 30 &", "echo $! > sleep.pid", "touch ready", "wait");
        using var cancellation = new CancellationTokenSource();
        var run = cli.RunAsync(Request, cancellation.Token);
        await UntilAsync(() => File.Exists(Path.Combine(_directory, "ready")));
        var clock = Stopwatch.StartNew();

        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.True(clock.Elapsed < Prompt);
        await UntilAsync(() => Directory.GetFiles(_directory, "*.pid").All(f => Running(f) is null));
    }

    [Fact]
    public async Task Orphan_holding_the_pipes_does_not_block_cancelling()
    {
        var cli = Cli(Print(Init), "(sleep 30 & echo $! > orphan.pid)", "touch ready", "sleep 30");
        using var cancellation = new CancellationTokenSource();
        var run = cli.RunAsync(Request, cancellation.Token);
        await UntilAsync(() => File.Exists(Path.Combine(_directory, "ready")));
        var clock = Stopwatch.StartNew();

        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.True(clock.Elapsed < Prompt);
    }

    [Fact]
    public async Task Orphan_holding_the_pipes_does_not_cost_the_answer()
    {
        var cli = Cli(ShortTimeout, Print(Init), "(sleep 30 & echo $! > orphan.pid)", Print(Assistant), Print(Result));

        var result = await cli.RunAsync(Request, TestContext.Current.CancellationToken);

        Assert.NotNull(result.Response);
    }

    [Fact]
    public async Task Cli_that_fails_to_start_working_is_a_limit_with_its_error_output()
    {
        var cli = Cli("echo 'unknown option' >&2", "exit 1");

        var result = await cli.RunAsync(Request, TestContext.Current.CancellationToken);

        Assert.Equal(WorkerFailureKind.Limit, result.Failure?.Kind);
        Assert.Contains("unknown option", result.Failure?.Message);
    }

    [Fact]
    public async Task Missing_executable_is_a_limit()
    {
        var cli = new ClaudeCli(Path.Combine(_directory, "missing"), _directory);

        var result = await cli.RunAsync(Request, TestContext.Current.CancellationToken);

        Assert.Equal(WorkerFailureKind.Limit, result.Failure?.Kind);
    }

    [Theory]
    [InlineData("""{"type":"system","subtype":"api_retry"}""", WorkerFailureKind.Limit)]
    [InlineData(Assistant, WorkerFailureKind.Error)]
    public async Task Timeout_blames_the_input_only_when_the_model_worked_on_it(string message, WorkerFailureKind expected)
    {
        var cli = Cli(ShortTimeout, Print(Init), Print(message), "sleep 30");

        var result = await cli.RunAsync(Request, TestContext.Current.CancellationToken);

        Assert.Equal(expected, result.Failure?.Kind);
    }

    [Theory]
    [InlineData("sleep 30")]
    [InlineData("cat /dev/zero")]
    public async Task Paid_extra_usage_is_noticed_even_without_a_result(string ending)
    {
        var cli = Cli(
            ShortTimeout, Print(Init),
            Print("""{"type":"rate_limit_event","rate_limit_info":{"status":"allowed","isUsingOverage":true}}"""),
            Print(Assistant), ending);

        var result = await cli.RunAsync(Request, TestContext.Current.CancellationToken);

        Assert.Equal(WorkerFailureKind.Limit, result.Failure?.Kind);
    }

    private static string Print(string line) => $"printf '%s\\n' '{line}'";

    private static string Echo(string expression) =>
        $$$"""printf '{"type":"result","is_error":false,"structured_output":{"a":"%s"}}\n' "{{{expression}}}" """;

    private ClaudeCli Cli(params string[] script) => new(Executable(script), _directory);

    private ClaudeCli Cli(TimeSpan timeout, params string[] script) => new(Executable(script), _directory, timeout);

    private string Executable(string[] script)
    {
        var path = Path.Combine(_directory, "claude");
        File.WriteAllText(path, string.Join('\n', ["#!/bin/sh", .. script, ""]));
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    private static Process? Running(string pidFile)
    {
        try
        {
            return Process.GetProcessById(int.Parse(File.ReadAllText(pidFile)));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        using var deadline = new CancellationTokenSource(Prompt);
        while (!condition())
        {
            await Task.Delay(20, deadline.Token);
        }
    }
}
