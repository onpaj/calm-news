using System.Collections;
using System.Runtime.InteropServices;

namespace CalmNews.Worker;

// Not top-level statements: the tests see the internals of this project, and a second global Program would clash with the API's.
internal static class Program
{
    private const string Cli = "claude";
    private const string StatsOption = "--stats";
    private static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private static async Task<int> Main(string[] args)
    {
        try
        {
            await RunAsync(IsStats(args));
            return 0;
        }
        catch (Exception e) when (e is WorkerSetupException or UnsafeCliException)
        {
            WorkerLog.Write(Console.Error, e.Message);
            return 1;
        }
    }

    private static bool IsStats(string[] args) => args switch
    {
        [] => false,
        [StatsOption] => true,
        _ => throw new WorkerSetupException($"The only option is {StatsOption}."),
    };

    private static async Task RunAsync(bool isStats)
    {
        var settings = WorkerSettings.From(Variables());
        using var stop = new CancellationTokenSource();
        using var interrupt = StopOn(PosixSignal.SIGINT, stop);
        using var termination = StopOn(PosixSignal.SIGTERM, stop);
        using var hangUp = StopOn(PosixSignal.SIGHUP, stop);

        if (isStats)
        {
            await WatchAsync(settings, stop.Token);
            return;
        }

        // Empty, so that the CLI finds no files or settings of a project.
        var directory = Directory.CreateTempSubdirectory("calm-worker-");
        try
        {
            var privateText = await new ClaudeSetup(Cli, directory.FullName, Home).CheckAsync(stop.Token);
            var cli = new ClaudeCli(Cli, directory.FullName, privateText);
            using var http = ServerClient.Connect(settings);
            Log($"Working for {settings.Server.Authority}, up to {settings.Concurrency} requests at once. Ctrl+C stops.");
            await new WorkerLoop(new ServerClient(http), cli, settings.Concurrency, TimeProvider.System, text => Log(privateText.Hide(text)))
                .RunAsync(stop.Token);
            Log("Stopped.");
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // Stopped before the work began.
        }
        finally
        {
            Delete(directory);
        }
    }

    /// <summary>Only reads from the server, so it can run next to a worker.</summary>
    private static async Task WatchAsync(WorkerSettings settings, CancellationToken ct)
    {
        using var http = ServerClient.Connect(settings);
        var monitor = new StatsMonitor(
            new ServerClient(http).GetStatsAsync, settings.Server.Authority, Console.Out, isLive: !Console.IsOutputRedirected,
            TimeProvider.System);
        await monitor.RunAsync(ct);
    }

    private static Dictionary<string, string> Variables() =>
        Environment.GetEnvironmentVariables().Cast<DictionaryEntry>().ToDictionary(v => (string)v.Key, v => (string?)v.Value ?? "");

    /// <summary>
    /// The first signal stops the worker in order, another one ends the process at once. Not so for SIGHUP:
    /// a closed terminal may send it twice, once by itself and once through the shell.
    /// </summary>
    private static PosixSignalRegistration StopOn(PosixSignal signal, CancellationTokenSource stop) =>
        PosixSignalRegistration.Create(signal, context =>
        {
            context.Cancel = signal == PosixSignal.SIGHUP || !stop.IsCancellationRequested;
            stop.Cancel();
        });

    private static void Log(string text) => WorkerLog.Write(Console.Out, WorkerLog.Line(DateTimeOffset.Now, text));

    private static void Delete(DirectoryInfo directory)
    {
        try
        {
            directory.Delete(recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Must not hide why the worker ended.
            Log(new PrivateText(null, Home).Hide($"The temporary directory could not be deleted: {e.Message}"));
        }
    }
}
