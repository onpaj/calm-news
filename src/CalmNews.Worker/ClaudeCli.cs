using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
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

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly TimeSpan? _timeout;

    internal ClaudeCli(string executable, string workingDirectory, TimeSpan timeout) : this(executable, workingDirectory) =>
        _timeout = timeout;

    public async Task<WorkerResult> RunAsync(LlmRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var process = new Process { StartInfo = StartInfo(request) };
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
            var errorOutput = await CommunicateAsync(process, request.User, messages, deadline.Token);
            return ClaudeStream.Read(messages, request, errorOutput);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return TimedOut(messages, request);
        }
        finally
        {
            await StopAsync(process);
        }
    }

    private ProcessStartInfo StartInfo(LlmRequest request)
    {
        var info = new ProcessStartInfo(executable, ClaudeCommand.Arguments(request))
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
    /// <returns>The error output.</returns>
    private static async Task<string> CommunicateAsync(
        Process process, string input, List<JsonNode> messages, CancellationToken ct)
    {
        // All three at once, or a full pipe would block the process. The waits are cancelled separately because
        // a read may ignore its token while some orphan of the process keeps the pipe open.
        var writing = WriteAsync(process.StandardInput, input, ct);
        var errors = process.StandardError.ReadToEndAsync(ct);
        var isChecked = false;
        while (await process.StandardOutput.ReadLineAsync(ct).AsTask().WaitAsync(ct) is { } line)
        {
            if (Parse(line) is not { } message)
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
        return errorOutput;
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

    private static JsonObject? Parse(string line)
    {
        try
        {
            return JsonNode.Parse(line) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool HasModelStarted(IReadOnlyList<JsonNode> messages) => ClaudeStream.OfType(messages, "assistant").Any();

    private static WorkerResult TimedOut(IReadOnlyList<JsonNode> messages, LlmRequest request)
    {
        // The process was done and only its pipes stayed open.
        if (ClaudeStream.OfType(messages, "result").Any())
        {
            return ClaudeStream.Read(messages, request, "");
        }

        // Without a connection the CLI only keeps retrying, which says nothing about the input.
        return ClaudeStream.Failed(
            HasModelStarted(messages) ? WorkerFailureKind.Error : WorkerFailureKind.Limit, "The CLI did not finish in time.");
    }

    private static async Task StopAsync(Process process)
    {
        if (!process.HasExited)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None);
        }

        process.StandardOutput.Dispose();
        process.StandardError.Dispose();
    }
}
