using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;

namespace CalmNews.Worker;

/// <summary>Finds out before the work begins whether the CLI can be used, and what its answers must not contain.</summary>
public sealed class ClaudeSetup(string executable, string workingDirectory, string homeDirectory)
{
    private const int MaxOutputLength = 10_000;
    private const string UnreadableMessage =
        "claude auth status --json gave no readable answer, so the worker does not know which address to keep private.";

    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

    private readonly TimeSpan _timeout = DefaultTimeout;

    internal ClaudeSetup(string executable, string workingDirectory, string homeDirectory, TimeSpan timeout)
        : this(executable, workingDirectory, homeDirectory) => _timeout = timeout;

    /// <exception cref="WorkerSetupException">The CLI cannot be started, or nobody is logged in.</exception>
    public async Task<PrivateText> CheckAsync(CancellationToken ct)
    {
        var version = await RunAsync(["--version"], ct);
        if (version.ExitCode != 0)
        {
            throw new WorkerSetupException($"claude --version failed with exit code {version.ExitCode}");
        }

        var status = ReadStatus((await RunAsync(["auth", "status", "--json"], ct)).Output);
        return status.LoggedIn switch
        {
            true => new PrivateText(status.Email, homeDirectory),
            false => throw new WorkerSetupException("claude is not logged in. Run claude and log in with the subscription."),
            null => throw new WorkerSetupException(UnreadableMessage),
        };
    }

    // The exit code is not checked: without a login it is an error, and the output says more.
    private static AuthStatus ReadStatus(string output)
    {
        try
        {
            return JsonSerializer.Deserialize<AuthStatus>(output, JsonSerializerOptions.Web) ?? new AuthStatus();
        }
        catch (JsonException)
        {
            // Without the cause, which could quote the output.
            throw new WorkerSetupException(UnreadableMessage);
        }
    }

    private async Task<(int ExitCode, string Output)> RunAsync(IReadOnlyList<string> arguments, CancellationToken ct)
    {
        using var process = new Process { StartInfo = ClaudeProcess.StartInfo(executable, workingDirectory, arguments) };
        try
        {
            process.Start();
        }
        catch (Win32Exception)
        {
            throw new WorkerSetupException("claude was not found on PATH");
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(_timeout);
        try
        {
            // Both at once, or a full pipe would block the process.
            var errors = ProcessOutput.ReadBeginningAsync(process.StandardError, MaxOutputLength, deadline.Token);
            var output = await ProcessOutput.ReadBeginningAsync(process.StandardOutput, MaxOutputLength, deadline.Token);
            await errors;
            await process.WaitForExitAsync(deadline.Token);
            // Ctrl+C reaches the process as well.
            ct.ThrowIfCancellationRequested();
            return (process.ExitCode, output);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new WorkerSetupException(
                $"claude {string.Join(' ', arguments)} did not finish within {_timeout.TotalSeconds} s");
        }
        finally
        {
            await ClaudeProcess.StopAsync(process, ClaudeProcess.KillTree, new PrivateText(null, homeDirectory));
        }
    }

    private record AuthStatus(bool? LoggedIn = null, string? Email = null);
}
