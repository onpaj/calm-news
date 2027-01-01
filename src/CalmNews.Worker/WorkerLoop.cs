using System.Net;
using System.Runtime.ExceptionServices;
using CalmNews.Core.Llm;

namespace CalmNews.Worker;

/// <summary>Takes requests from the server, runs them and brings back the answers. Runs only once.</summary>
public sealed class WorkerLoop(IWorkerServer server, IClaudeRunner runner, int concurrency, TimeProvider time, Action<string> log)
{
    private static readonly TimeSpan HeartbeatPeriod = TimeSpan.FromSeconds(30);

    // A connection that died while the computer slept must not outlast the 90 s after which the server forgets the worker.
    private static readonly TimeSpan HeartbeatTimeout = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan FirstRetryDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan MaxDeliveryTime = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan MaxShutdownTime = TimeSpan.FromSeconds(5);

    private static readonly WorkerResult Stopped =
        new(Failure: new WorkerFailure(WorkerFailureKind.Stopped, "The local worker has stopped."));

    private readonly CancellationTokenSource _stop = new();

    // Set off a while after the stop; until then the server should still hear about the jobs.
    private readonly CancellationTokenSource _giveUp = new(Timeout.InfiniteTimeSpan, time);

    private IReadOnlyList<Task> _jobs = [];
    private Exception? _fatal;
    private volatile bool _isKeyRefused;

    /// <summary>Ends after a cancellation, once the server knows about every job.</summary>
    /// <exception cref="WorkerSetupException" />
    /// <exception cref="UnsafeCliException" />
    public async Task RunAsync(CancellationToken ct)
    {
        await using var deadline = _stop.Token.Register(() => _giveUp.CancelAfter(MaxShutdownTime));
        await using var cancellation = ct.Register(_stop.Cancel);
        await Task.WhenAll(GuardAsync(ClaimJobsAsync), GuardAsync(SendHeartbeatsAsync));
        await Task.WhenAll(_jobs);
        // Last of all: a claim or a heartbeat after it would make the server count on this worker again.
        await ReportStopAsync();
        if (_fatal is not null)
        {
            ExceptionDispatchInfo.Throw(_fatal);
        }
    }

    /// <summary>Whatever goes wrong in one part stops them all.</summary>
    private async Task GuardAsync(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
            // The expected end.
        }
        catch (Exception e)
        {
            StopBecauseOf(e);
        }
    }

    private void StopBecauseOf(Exception reason)
    {
        if (reason is WorkerSetupException)
        {
            _isKeyRefused = true;
        }

        Interlocked.CompareExchange(ref _fatal, reason, null);
        _stop.Cancel();
    }

    /// <summary>Releases also the jobs this worker never heard of, because the answer to the last claim was lost.</summary>
    private async Task ReportStopAsync()
    {
        if (_isKeyRefused)
        {
            return;
        }

        try
        {
            await server.StopAsync(_giveUp.Token);
        }
        catch (Exception e)
        {
            // Must not hide why the worker ended.
            log($"The server could not be told that the worker stopped: {e.Message}");
        }
    }

    private async Task ClaimJobsAsync()
    {
        while (true)
        {
            _jobs = [.. _jobs.Where(j => !j.IsCompleted)];
            if (_jobs.Count == concurrency)
            {
                await Task.WhenAny(_jobs).WaitAsync(_stop.Token);
                continue;
            }

            var capacity = concurrency - _jobs.Count;
            var claimed = await RetryAsync("Asking for work", ct => server.ClaimAsync(capacity, ct), _stop.Token);
            // Even when the worker is stopping by now: the server counts on an answer to each of them.
            _jobs = [.. _jobs, .. claimed.Select(job => GuardAsync(() => WorkAsync(job)))];
        }
    }

    /// <summary>On its own, because claims pause while all slots are busy.</summary>
    private async Task SendHeartbeatsAsync()
    {
        while (true)
        {
            await Task.Delay(HeartbeatPeriod, time, _stop.Token);
            await RetryAsync("Heartbeat", async _ =>
            {
                // Not cancelled by the stop: an abandoned heartbeat could reach the server after the report of the stop.
                using var limit = new CancellationTokenSource(HeartbeatTimeout, time);
                using var end = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, _giveUp.Token);
                await server.HeartbeatAsync(end.Token);
                return true;
            }, _stop.Token);
        }
    }

    private async Task WorkAsync(WorkerJob job)
    {
        var start = time.GetTimestamp();
        var result = await ExecuteAsync(job.Request);
        var duration = time.GetElapsedTime(start);
        var problem = await DeliverAsync(job.Id, result);

        var stage = job.Request.MaxSearches > 0 ? "review" : "triage";
        log($"{stage} {job.Request.Model} {duration.TotalSeconds:F1} s: {Describe(result)}{problem}");
    }

    private async Task<WorkerResult> ExecuteAsync(LlmRequest request)
    {
        try
        {
            _stop.Token.ThrowIfCancellationRequested();
            return UnlessStopping(await runner.RunAsync(request, _stop.Token));
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
            return Stopped;
        }
        catch (UnsafeCliException e)
        {
            StopBecauseOf(e);
            return Stopped;
        }
        catch (Exception e)
        {
            // Only the type goes out: nobody has checked the message for private text.
            log($"Unexpected {e.GetType().Name} while running a request.");
            return UnlessStopping(new WorkerResult(
                Failure: new WorkerFailure(WorkerFailureKind.Error, $"Unexpected {e.GetType().Name} in the worker.")));
        }
    }

    /// <summary>Ctrl+C reaches the CLI as well, so a failure during the shutdown says nothing about the input.</summary>
    private WorkerResult UnlessStopping(WorkerResult result) =>
        result.Failure is not null && _stop.IsCancellationRequested ? Stopped : result;

    // The message of an error may quote the answer of the model, which does not belong in the log.
    private static string Describe(WorkerResult result) => result.Failure switch
    {
        null => "done",
        { Kind: WorkerFailureKind.Limit } limit => $"limit, {limit.Message}",
        { Kind: WorkerFailureKind.Stopped } => "stopped",
        _ => "error",
    };

    /// <returns>What to add to the log line; empty when the server took the result.</returns>
    private async Task<string> DeliverAsync(Guid id, WorkerResult result)
    {
        try
        {
            return await SendUntilStoppedAsync(id, result);
        }
        catch (OperationCanceledException)
        {
            return ", but the result could not be delivered";
        }
    }

    private async Task<string> SendUntilStoppedAsync(Guid id, WorkerResult result)
    {
        const string action = "Sending a result";
        using var limit = new CancellationTokenSource(MaxDeliveryTime, time);
        using var end = CancellationTokenSource.CreateLinkedTokenSource(limit.Token, _stop.Token);
        try
        {
            return await RetryAsync(action, ct => SendAsync(id, result, ct), end.Token);
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
            // Starts over at once, because the next try could come only after the worker has ended.
            return await RetryAsync(action, ct => SendAsync(id, UnlessStopping(result), ct), _giveUp.Token);
        }
    }

    private async Task<string> SendAsync(Guid id, WorkerResult result, CancellationToken ct)
    {
        try
        {
            return await server.SendResultAsync(id, result, ct) ? "" : ", but the server no longer wants it";
        }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.BadRequest)
        {
            return ", but the server refused the result as invalid";
        }
    }

    /// <summary>Repeats the call while the server cannot be used, until the token is cancelled.</summary>
    private async Task<T> RetryAsync<T>(string action, Func<CancellationToken, Task<T>> call, CancellationToken ct)
    {
        var delay = FirstRetryDelay;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                return await call(ct);
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
            {
                // Without a cancelled token it was a timeout of this one call.
                ct.ThrowIfCancellationRequested();
                log($"{action} failed, next try in {delay.TotalSeconds} s: {e.Message}");
            }

            await Task.Delay(delay, time, ct);
            delay = delay * 2 < MaxRetryDelay ? delay * 2 : MaxRetryDelay;
        }
    }
}
