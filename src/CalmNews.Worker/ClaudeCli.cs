using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using CalmNews.Core.Llm;

namespace CalmNews.Worker;

public interface IClaudeRunner
{
    /// <exception cref="UnsafeCliException">The worker must stop.</exception>
    Task<WorkerResult> RunAsync(LlmRequest request, CancellationToken ct);
}

/// <summary>Runs every request as its own process of the Claude CLI.</summary>
public sealed class ClaudeCli(string executable, string workingDirectory) : IClaudeRunner
{
    // The answer must reach the server before the server gives up on it.
    private static readonly TimeSpan DeliveryReserve = TimeSpan.FromSeconds(5);

    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(15);

    private static readonly TimeSpan MaxWaitForExit = TimeSpan.FromSeconds(2);

    private const int MaxOutputLength = 50_000_000;
    private const int MaxErrorOutputLength = 10_000;
    private const string TimeoutMessage = "The CLI did not finish in time.";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly TimeSpan? _timeout;
    private readonly Action<Process> _kill = process => process.Kill(entireProcessTree: true);

    internal ClaudeCli(string executable, string workingDirectory, TimeSpan timeout, Action<Process>? kill = null) : this(executable, workingDirectory)
    {
        _timeout = timeout;
        _kill = kill ?? _kill;
    }

    /// <exception cref="WorkerSetupException">The CLI cannot be started.</exception>
    public async Task CheckAsync(CancellationToken ct)
    {
        using var process = new Process { StartInfo = StartInfo(["--version"]) };
        try
        {
            process.Start();
        }
        catch (Win32Exception)
        {
            throw new WorkerSetupException("claude was not found on PATH");
        }

        var timeout = _timeout ?? CheckTimeout;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(deadline.Token);
            // Ctrl+C reaches the process as well.
            ct.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
            {
                throw new WorkerSetupException($"claude --version failed with exit code {process.ExitCode}");
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new WorkerSetupException($"claude --version did not finish within {timeout.TotalSeconds} s");
        }
        finally
        {
            await StopAsync(process);
        }
    }

    public async Task<WorkerResult> RunAsync(LlmRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var process = new Process { StartInfo = StartInfo(ClaudeCommand.Arguments(request)) };
        try
        {
            process.Start();
        }
        catch (Win32Exception e)
        {
            return ClaudeStream.Failed(WorkerFailureKind.Limit, e.Message);
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(_timeout ?? WorkerLimits.TimeoutFor(request) - DeliveryReserve);
        var messages = new List<JsonNode>();
        try
        {
            var errorOutput = await CommunicateAsync(process, ClaudeCommand.Input(request), messages, deadline.Token);
            return ClaudeStream.Read(messages, request, errorOutput);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return TimedOut(messages, request);
        }
        catch (OutputTooLongException e)
        {
            return ClaudeStream.Interrupted(messages, WorkerFailureKind.Error, e.Message);
        }
        finally
        {
            await StopAsync(process);
        }
    }

    private ProcessStartInfo StartInfo(IReadOnlyList<string> arguments)
    {
        var info = new ProcessStartInfo(executable, arguments)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
        };
        // It starts as a copy of the worker's own environment.
        var allowed = ClaudeCommand.Environment(info.Environment.ToDictionary(v => v.Key, v => v.Value ?? ""));
        info.Environment.Clear();
        foreach (var (name, value) in allowed)
        {
            info.Environment[name] = value;
        }

        return info;
    }

    /// <summary>Adds to the messages as they arrive, so that they are known even when the time runs out.</summary>
    /// <returns>The error output, or the exit code when there is none.</returns>
    private static async Task<string> CommunicateAsync(
        Process process, string input, List<JsonNode> messages, CancellationToken ct)
    {
        // All three at once, or a full pipe would block the process.
        var writing = WriteAsync(process.StandardInput, input, ct);
        var errors = ProcessOutput.ReadBeginningAsync(process.StandardError, MaxErrorOutputLength, ct);
        var isChecked = false;
        await foreach (var line in ProcessOutput.ReadLinesAsync(process.StandardOutput, MaxOutputLength, ct))
        {
            if (ClaudeMessage.Parse(line) is not { } message)
            {
                continue;
            }

            if (ClaudeStream.IsInit(message))
            {
                ClaudeStream.CheckInit(message);
                isChecked = true;
            }

            messages.Add(message);
            if (!isChecked && HasModelStarted(messages))
            {
                throw new UnsafeCliException("The CLI started working without saying how it is set up.");
            }
        }

        await writing.WaitAsync(ct);
        var errorOutput = await errors.WaitAsync(ct);
        await process.WaitForExitAsync(ct);
        return string.IsNullOrWhiteSpace(errorOutput)
            ? $"The CLI ended with exit code {process.ExitCode} and no explanation."
            : errorOutput;
    }

    private static async Task WriteAsync(StreamWriter input, string text, CancellationToken ct)
    {
        try
        {
            await using (input)
            {
                await input.WriteAsync(text.AsMemory(), ct);
            }
        }
        catch (IOException)
        {
            // The process has exited without reading everything. Its output says why.
        }
    }

    private static bool HasModelStarted(IReadOnlyList<JsonNode> messages) => ClaudeStream.OfType(messages, "assistant").Any();

    private static WorkerResult TimedOut(IReadOnlyList<JsonNode> messages, LlmRequest request)
    {
        // The process was done and only its pipes stayed open.
        if (ClaudeStream.OfType(messages, "result").Any())
        {
            return ClaudeStream.Read(messages, request, TimeoutMessage);
        }

        // Without a connection the CLI only keeps retrying, which says nothing about the input.
        return ClaudeStream.Interrupted(
            messages, HasModelStarted(messages) ? WorkerFailureKind.Error : WorkerFailureKind.Limit, TimeoutMessage);
    }

    private async Task StopAsync(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                _kill(process);
                await process.WaitForExitAsync(CancellationToken.None).WaitAsync(MaxWaitForExit);
            }
        }
        catch (Exception e) when (e is AggregateException or Win32Exception or InvalidOperationException or TimeoutException)
        {
            // The outcome of the request is known already and matters more, but the owner should look at the process.
            WorkerLog.Write(Console.Error, $"The CLI process could not be stopped: {e.Message}");
        }
        finally
        {
            process.StandardOutput.Dispose();
            process.StandardError.Dispose();
        }
    }
}
