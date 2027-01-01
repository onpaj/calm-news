using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json.Nodes;
using CalmNews.Core.Llm;

namespace CalmNews.Worker;

public interface IClaudeRunner
{
    /// <exception cref="UnsafeCliException">The worker must stop.</exception>
    Task<WorkerResult> RunAsync(LlmRequest request, CancellationToken ct);
}

/// <summary>Runs every request as its own process of the Claude CLI.</summary>
public sealed class ClaudeCli(string executable, string workingDirectory, PrivateText privateText) : IClaudeRunner
{
    // The answer must reach the server before the server gives up on it.
    private static readonly TimeSpan DeliveryReserve = TimeSpan.FromSeconds(5);

    private const int MaxOutputLength = 50_000_000;
    private const int MaxErrorOutputLength = 10_000;
    private const string TimeoutMessage = "The CLI did not finish in time.";

    private readonly TimeSpan? _timeout;
    private readonly Action<Process> _kill = ClaudeProcess.KillTree;

    internal ClaudeCli(
        string executable, string workingDirectory, PrivateText privateText, TimeSpan timeout, Action<Process>? kill = null)
        : this(executable, workingDirectory, privateText)
    {
        _timeout = timeout;
        _kill = kill ?? _kill;
    }

    public async Task<WorkerResult> RunAsync(LlmRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var process = new Process { StartInfo = ClaudeProcess.StartInfo(executable, workingDirectory, ClaudeCommand.Arguments(request)) };
        try
        {
            process.Start();
        }
        catch (Win32Exception e)
        {
            return ClaudeStream.Failed(WorkerFailureKind.Limit, privateText.Hide(e.Message));
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(_timeout ?? WorkerLimits.TimeoutFor(request) - DeliveryReserve);
        var messages = new List<JsonNode>();
        try
        {
            var errorOutput = await CommunicateAsync(process, ClaudeCommand.Input(request), messages, deadline.Token);
            return ClaudeStream.Read(messages, request, errorOutput, privateText);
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
            await ClaudeProcess.StopAsync(process, _kill, privateText);
        }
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

    private WorkerResult TimedOut(IReadOnlyList<JsonNode> messages, LlmRequest request)
    {
        // The process was done and only its pipes stayed open.
        if (ClaudeStream.OfType(messages, "result").Any())
        {
            return ClaudeStream.Read(messages, request, TimeoutMessage, privateText);
        }

        // Without a connection the CLI only keeps retrying, which says nothing about the input.
        return ClaudeStream.Interrupted(
            messages, HasModelStarted(messages) ? WorkerFailureKind.Error : WorkerFailureKind.Limit, TimeoutMessage);
    }
}
