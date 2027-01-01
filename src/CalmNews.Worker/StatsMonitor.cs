using CalmNews.Core.Llm;

namespace CalmNews.Worker;

/// <summary>Keeps the statistics on the screen up to date.</summary>
/// <param name="isLive">False when the output goes to a file or a pipe; then it is written only once.</param>
internal sealed class StatsMonitor(
    Func<CancellationToken, Task<WorkerStats>> load, string server, TextWriter output, bool isLive, TimeProvider time)
{
    private const string Home = "\e[H";
    private const string ClearScreen = "\e[2J";
    private const string ClearRestOfLine = "\e[K";
    private const string ClearBelow = "\e[J";

    private static readonly TimeSpan Period = TimeSpan.FromSeconds(2);

    /// <summary>Ends with a cancellation, or after the first statistics when not live.</summary>
    /// <exception cref="WorkerSetupException" />
    /// <exception cref="HttpRequestException">Only when not live.</exception>
    public async Task RunAsync(CancellationToken ct)
    {
        if (!isLive)
        {
            foreach (var line in Render(await load(ct))) WorkerLog.Write(output, line);
            return;
        }

        output.Write(ClearScreen);
        IReadOnlyList<string> panel = ["Waiting for the server..."];
        try
        {
            while (true)
            {
                (panel, var problem) = await RefreshAsync(panel, ct);
                Draw([.. panel, "", problem ?? "Ctrl+C ends."]);
                await Task.Delay(Period, time, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The expected end.
        }
    }

    /// <summary>An outage leaves the last numbers on the screen and says that they are old.</summary>
    private async Task<(IReadOnlyList<string> Panel, string? Problem)> RefreshAsync(IReadOnlyList<string> last, CancellationToken ct)
    {
        try
        {
            return (Render(await load(ct)), null);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            return (last, $"NOT UP TO DATE, the server cannot be used: {e.Message}");
        }
    }

    private IReadOnlyList<string> Render(WorkerStats stats) => StatsPanel.Render(stats, server, time.LocalTimeZone);

    // Written over the old text and in one piece, so that the screen does not flicker.
    private void Draw(IReadOnlyList<string> lines)
    {
        output.Write(Home + string.Concat(lines.Select(line => WorkerLog.Clean(line) + ClearRestOfLine + "\n")) + ClearBelow);
        output.Flush();
    }
}
