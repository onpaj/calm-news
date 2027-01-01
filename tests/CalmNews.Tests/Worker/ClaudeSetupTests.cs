using System.Diagnostics;
using System.Runtime.Versioning;
using CalmNews.Worker;

namespace CalmNews.Tests.Worker;

/// <summary>A shell script stands in for the CLI, which CI does not have.</summary>
[UnsupportedOSPlatform("windows")]
public sealed class ClaudeSetupTests : IDisposable
{
    private const string Home = "/Users/jana";
    private const string Email = "jana.testova@example.com";
    private const string Unreadable =
        "claude auth status --json gave no readable answer, so the worker does not know which address to keep private.";

    private static readonly TimeSpan ShortTimeout = TimeSpan.FromSeconds(2);

    private readonly string _directory = Directory.CreateTempSubdirectory("calm-worker-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public async Task Learns_the_address_without_the_secrets_of_the_worker()
    {
        const string name = "CALM_WORKER_KEY";
        Environment.SetEnvironmentVariable(name, "x");
        try
        {
            var setup = Setup(
                """[ -z "$CALM_WORKER_KEY" ] || exit 9""",
                """[ "$*" = --version ] && exit 0""",
                """[ "$*" = "auth status --json" ] || exit 8""",
                Status($$"""{"loggedIn": true, "authMethod": "x", "email": "{{Email}}"}"""));

            var privateText = await setup.CheckAsync(Ct);

            Assert.True(privateText.IsIn(Email));
            Assert.True(privateText.IsIn(Home));
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    [Theory]
    [InlineData("""{"loggedIn":true}""")]
    [InlineData("""{"loggedIn":true,"email":null}""")]
    public async Task Without_an_address_only_the_home_directory_is_guarded(string status)
    {
        var privateText = await Setup(Status(status)).CheckAsync(Ct);

        Assert.False(privateText.IsIn(Email));
        Assert.True(privateText.IsIn(Home));
    }

    [Theory]
    [InlineData("exit 0")]
    [InlineData("exit 1")]
    public async Task Missing_login_is_a_setup_error(string ending)
    {
        var error = await FailureOf(Setup(
            """[ "$*" = --version ] && exit 0""", Status("""{"loggedIn":false}"""), ending));

        Assert.Equal("claude is not logged in. Run claude and log in with the subscription.", error.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("Logged in as jana.testova@example.com")]
    [InlineData("""{"loggedIn":"yes","email":"jana.testova@example.com"}""")]
    [InlineData("""{"loggedIn":true,"email":["jana.testova@example.com"]}""")]
    [InlineData("""{"loggedIn":true,"email":"jana\ud83d"}""")]
    public async Task Unreadable_status_is_a_setup_error_that_does_not_quote_it(string output) =>
        Assert.Equal(Unreadable, (await FailureOf(Setup(Status(output)))).Message);

    [Fact]
    public async Task Missing_cli_is_a_setup_error()
    {
        var setup = new ClaudeSetup(Path.Combine(_directory, "missing"), _directory, Home);

        Assert.Equal("claude was not found on PATH", (await FailureOf(setup)).Message);
    }

    [Fact]
    public async Task Broken_cli_is_a_setup_error() =>
        Assert.Equal("claude --version failed with exit code 3", (await FailureOf(Setup("exit 3"))).Message);

    [Theory]
    [InlineData("--version", ":")]
    [InlineData("auth status --json", """[ "$*" = --version ] && exit 0""")]
    public async Task Hanging_cli_is_a_setup_error_and_is_killed(string command, string beginning)
    {
        var setup = new ClaudeSetup(
            Executable([beginning, "echo $$ > cli.pid", "exec sleep 30"]), _directory, Home, ShortTimeout);

        var error = await FailureOf(setup);

        Assert.Equal($"claude {command} did not finish within 2 s", error.Message);
        var pid = int.Parse(await File.ReadAllTextAsync(Path.Combine(_directory, "cli.pid"), Ct));
        Assert.Throws<ArgumentException>(() => Process.GetProcessById(pid));
    }

    private static Task<WorkerSetupException> FailureOf(ClaudeSetup setup) =>
        Assert.ThrowsAsync<WorkerSetupException>(() => setup.CheckAsync(Ct));

    private static string Status(string json) => $"printf '%s\\n' '{json}'";

    private ClaudeSetup Setup(params string[] script) => new(Executable(script), _directory, Home);

    private string Executable(string[] script)
    {
        var path = Path.Combine(_directory, "claude");
        File.WriteAllText(path, string.Join('\n', ["#!/bin/sh", .. script, ""]));
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }
}
