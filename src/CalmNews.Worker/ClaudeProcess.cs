using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace CalmNews.Worker;

/// <summary>Starts and ends processes of the Claude CLI, all of them with the same isolation.</summary>
internal static class ClaudeProcess
{
    private static readonly TimeSpan MaxWaitForExit = TimeSpan.FromSeconds(2);
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    public static ProcessStartInfo StartInfo(string executable, string workingDirectory, IReadOnlyList<string> arguments)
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

    public static void KillTree(Process process) => process.Kill(entireProcessTree: true);

    public static async Task StopAsync(Process process, Action<Process> kill, PrivateText privateText)
    {
        try
        {
            if (!process.HasExited)
            {
                kill(process);
                await process.WaitForExitAsync(CancellationToken.None).WaitAsync(MaxWaitForExit);
            }
        }
        catch (Exception e) when (e is AggregateException or Win32Exception or InvalidOperationException or TimeoutException)
        {
            // The outcome is known already and matters more, but the owner should look at the process.
            WorkerLog.Write(Console.Error, privateText.Hide($"The CLI process could not be stopped: {e.Message}"));
        }
        finally
        {
            process.StandardOutput.Dispose();
            process.StandardError.Dispose();
        }
    }
}
