using System.Collections.Concurrent;
using System.Threading.Channels;
using CalmNews.Core.Llm;
using CalmNews.Worker;
using Microsoft.Extensions.Time.Testing;

namespace CalmNews.Tests.Worker;

/// <summary>Remembers the started timers, so that a test moves the time only after the loop began to wait.</summary>
internal sealed class RecordingTime() : FakeTimeProvider(new DateTimeOffset(2027, 1, 1, 6, 0, 0, TimeSpan.Zero))
{
    private readonly ConcurrentQueue<TimeSpan> _timers = new();

    public int TimersOf(TimeSpan length) => _timers.Count(t => t == length);

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = base.CreateTimer(callback, state, dueTime, period);
        _timers.Enqueue(dueTime);
        return timer;
    }
}

internal sealed class FakeServer(TimeProvider time) : IWorkerServer
{
    private readonly Channel<WorkerJob> _jobs = Channel.CreateUnbounded<WorkerJob>();

    public ConcurrentQueue<(int Capacity, DateTimeOffset At)> Claims { get; } = new();
    public ConcurrentQueue<DateTimeOffset> Heartbeats { get; } = new();
    public ConcurrentQueue<(Guid Id, WorkerResult Result)> Results { get; } = new();


    /// <summary>Names of all calls in the order in which they arrived.</summary>
    public ConcurrentQueue<string> Calls { get; } = new();

    public Action OnClaim { get; set; } = () => { };

    /// <summary>Called when the jobs are already on their way to the worker.</summary>
    public Action OnHandOut { get; set; } = () => { };
    public Func<CancellationToken, Task> OnHeartbeat { get; set; } = _ => Task.CompletedTask;

    /// <summary>Called after the result was recorded.</summary>
    public Func<WorkerResult, bool> OnResult { get; set; } = _ => true;

    public Action OnStop { get; set; } = () => { };

    public Guid Add(LlmRequest request)
    {
        var job = new WorkerJob(Guid.NewGuid(), request);
        Assert.True(_jobs.Writer.TryWrite(job));
        return job.Id;
    }

    public async Task<IReadOnlyList<WorkerJob>> ClaimAsync(int capacity, CancellationToken ct)
    {
        Calls.Enqueue("claim");
        Claims.Enqueue((capacity, time.GetUtcNow()));
        OnClaim();
        await _jobs.Reader.WaitToReadAsync(ct);
        var jobs = new List<WorkerJob>();
        while (jobs.Count < capacity && _jobs.Reader.TryRead(out var job)) jobs.Add(job);
        OnHandOut();
        return jobs;
    }

    public Task HeartbeatAsync(CancellationToken ct)
    {
        Calls.Enqueue("heartbeat");
        Heartbeats.Enqueue(time.GetUtcNow());
        return OnHeartbeat(ct);
    }

    public Task<bool> SendResultAsync(Guid id, WorkerResult result, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Calls.Enqueue("result");
        Results.Enqueue((id, result));
        return Task.FromResult(OnResult(result));
    }

    public Task StopAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        Calls.Enqueue("stop");
        OnStop();
        return Task.CompletedTask;
    }
}

internal sealed class FakeRunner(Func<LlmRequest, CancellationToken, Task<WorkerResult>> run) : IClaudeRunner
{
    private readonly Lock _lock = new();
    private int _running;

    public int Started { get; private set; }
    public int MostAtOnce { get; private set; }

    public async Task<WorkerResult> RunAsync(LlmRequest request, CancellationToken ct)
    {
        lock (_lock)
        {
            Started++;
            MostAtOnce = Math.Max(MostAtOnce, ++_running);
        }

        try
        {
            return await run(request, ct);
        }
        finally
        {
            lock (_lock) _running--;
        }
    }
}
