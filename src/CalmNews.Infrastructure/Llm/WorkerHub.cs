using CalmNews.Core.Llm;

namespace CalmNews.Infrastructure.Llm;

/// <param name="IsConnected">Heard from lately, even if it may not get work because of a cool-down.</param>
/// <param name="CoolDownUntil">Set only while the cool-down lasts.</param>
public record WorkerStatus(
    bool IsEnabled, bool IsConnected, bool IsAvailable, DateTimeOffset? LastSeenAt, DateTimeOffset? CoolDownUntil);

/// <param name="Unclaimed">Requests the worker has not taken yet.</param>
/// <param name="Running">Requests the worker is working on.</param>
public record WorkerLoad(int Unclaimed, int Running, WorkerActivity LastMinute);

/// <summary>The worker could not do the work; says nothing about the input.</summary>
public class WorkerUnavailableException(string message) : Exception(message);

/// <summary>
/// Requests waiting for the local worker. A request is either unclaimed, claimed or gone, and every move
/// happens under the gate. Whoever removes it decides how it ends; everyone else finds nothing to remove.
/// </summary>
public sealed class WorkerHub(TimeProvider time, bool isEnabled)
{
    private const int ErrorsBeforeCoolDown = 3;
    private const string StoppedMessage = "The local worker has stopped.";

    private static readonly TimeSpan ActivityWindow = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan SeenWindow = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan ClaimDeadline = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan DefaultCoolDown = TimeSpan.FromMinutes(30);

    // The longest window of the subscription. The time comes from outside, so it must not switch the worker off for good.
    private static readonly TimeSpan MaxCoolDown = TimeSpan.FromDays(7);

    private readonly Lock _gate = new();
    private readonly List<PendingRequest> _unclaimed = [];
    private readonly Dictionary<Guid, PendingRequest> _claimed = [];

    // One input that always fails is a problem of the input, so only different ones speak against the worker.
    private readonly HashSet<string> _failedInputs = [];

    // Oldest first, only for the statistics.
    private readonly Queue<Answer> _answers = [];

    // Wakes the waiting claim, which then looks at the state again under the gate.
    private TaskCompletionSource _change = NewChange();

    // The only claim that may take requests. The worker has one at a time, so an older one still waiting has lost its
    // connection, and nobody would receive what it takes.
    private object? _currentClaim;

    private DateTimeOffset? _lastSeenAt;
    private DateTimeOffset? _coolDownUntil;

    public bool IsAvailable => Status.IsAvailable;

    public WorkerStatus Status
    {
        get
        {
            lock (_gate)
            {
                var now = time.GetUtcNow();
                var coolDownUntil = _coolDownUntil > now ? _coolDownUntil : null;
                var isConnected = isEnabled && now - _lastSeenAt <= SeenWindow;
                return new WorkerStatus(isEnabled, isConnected, isConnected && coolDownUntil is null, _lastSeenAt, coolDownUntil);
            }
        }
    }

    public WorkerLoad Load
    {
        get
        {
            lock (_gate)
            {
                ForgetOldAnswers();
                var activity = new WorkerActivity(
                    _answers.Count, _answers.Count(a => a.IsFailure), _answers.Aggregate(LlmUsage.Zero, (sum, a) => sum + a.Usage));
                return new WorkerLoad(_unclaimed.Count, _claimed.Count, activity);
            }
        }
    }

    /// <summary>The worker is alive.</summary>
    public void Touch()
    {
        lock (_gate)
        {
            _lastSeenAt = time.GetUtcNow();
        }
    }

    /// <summary>
    /// Hands out the oldest requests, or waits for the first one. Empty when none came in time, or when a newer claim
    /// or a stop ended this one.
    /// </summary>
    public async Task<IReadOnlyList<WorkerJob>> ClaimAsync(int capacity, TimeSpan wait, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var claim = StartClaim();
        using var expiry = new CancellationTokenSource(wait, time);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(expiry.Token, ct);
        try
        {
            while (true)
            {
                // Nobody would receive what an abandoned claim takes.
                ct.ThrowIfCancellationRequested();
                Task change;
                lock (_gate)
                {
                    if (_currentClaim != claim)
                    {
                        return [];
                    }

                    var jobs = Take(capacity);
                    if (jobs.Count > 0)
                    {
                        return jobs;
                    }

                    change = _change.Task;
                }

                await change.WaitAsync(stop.Token);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return [];
        }
    }

    /// <returns>False when the request is unknown, expired or already completed.</returns>
    public bool Complete(Guid id, WorkerResult result)
    {
        lock (_gate)
        {
            if (!_claimed.Remove(id, out var pending))
            {
                return false;
            }

            Remember(result);
            switch (result)
            {
                case { Response: { } response, Failure: null }:
                    _failedInputs.Clear();
                    pending.Succeed(response with { IsLocal = true });
                    break;
                case { Response: null, Failure: { Kind: WorkerFailureKind.Limit } limit }:
                    StartCoolDown(limit.RetryAt);
                    pending.Fail(new WorkerUnavailableException(limit.Message));
                    break;
                case { Response: null, Failure: { Kind: WorkerFailureKind.Stopped } stopped }:
                    _lastSeenAt = null;
                    ReleaseUnclaimed(StoppedMessage);
                    pending.Fail(new WorkerUnavailableException(stopped.Message));
                    break;
                case { Response: null, Failure: { } error }:
                    FailInput(pending, error.Message);
                    break;
                default:
                    FailInput(pending, "The local worker must send either a response or a failure.");
                    break;
            }

            return true;
        }
    }

    /// <summary>
    /// The worker has ended. It may not know about all of its requests, because the answer to its last claim can get lost,
    /// so everything still open is released. That says nothing about the inputs.
    /// </summary>
    public void Stop()
    {
        lock (_gate)
        {
            _lastSeenAt = null;
            _currentClaim = null;
            WakeClaim();
            ReleaseUnclaimed(StoppedMessage);
            foreach (var pending in _claimed.Values)
            {
                pending.Fail(new WorkerUnavailableException(StoppedMessage));
            }

            _claimed.Clear();
        }
    }

    public async Task<LlmResponse> ExecuteAsync(LlmRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var pending = new PendingRequest(request);
        lock (_gate)
        {
            // No request can enter during a cool-down, and its start empties the queue, so claims need no check.
            if (!IsAvailable)
            {
                throw new WorkerUnavailableException("The local worker is not available.");
            }

            _unclaimed.Add(pending);
            pending.SetDeadline(time, ClaimDeadline, () => ExpireUnclaimed(pending));
            WakeClaim();
        }

        await using var cancellation = ct.Register(() => Cancel(pending, ct));
        return await pending.Response;
    }

    // Claims must not continue inside the gate.
    private static TaskCompletionSource NewChange() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>In one step with the sign of life, so that a stop comes either before both or after both.</summary>
    private object StartClaim()
    {
        var claim = new object();
        lock (_gate)
        {
            _lastSeenAt = time.GetUtcNow();
            _currentClaim = claim;
            WakeClaim();
        }

        return claim;
    }

    private void WakeClaim()
    {
        _change.SetResult();
        _change = NewChange();
    }

    private List<WorkerJob> Take(int capacity)
    {
        var taken = _unclaimed.Take(capacity).ToList();
        _unclaimed.RemoveRange(0, taken.Count);
        foreach (var pending in taken)
        {
            _claimed.Add(pending.Id, pending);
            pending.SetDeadline(time, WorkerLimits.TimeoutFor(pending.Request), () => ExpireClaimed(pending));
        }

        return [.. taken.Select(p => new WorkerJob(p.Id, p.Request))];
    }

    private void ExpireUnclaimed(PendingRequest pending)
    {
        lock (_gate)
        {
            if (_unclaimed.Remove(pending))
            {
                pending.Fail(new WorkerUnavailableException("The local worker did not claim the request in time."));
            }
        }
    }

    private void ExpireClaimed(PendingRequest pending)
    {
        lock (_gate)
        {
            if (_claimed.Remove(pending.Id))
            {
                FailInput(pending, "The local worker did not answer in time.");
            }
        }
    }

    private void Cancel(PendingRequest pending, CancellationToken ct)
    {
        lock (_gate)
        {
            if (_unclaimed.Remove(pending) || _claimed.Remove(pending.Id))
            {
                pending.Cancel(ct);
            }
        }
    }

    private void Remember(WorkerResult result)
    {
        // A request given back at the end of the worker was not answered.
        if (result.Failure?.Kind == WorkerFailureKind.Stopped)
        {
            return;
        }

        ForgetOldAnswers();
        _answers.Enqueue(new Answer(time.GetUtcNow(), result.Response is null, result.Response?.Usage ?? LlmUsage.Zero));
    }

    private void ForgetOldAnswers()
    {
        var since = time.GetUtcNow() - ActivityWindow;
        while (_answers.TryPeek(out var oldest) && oldest.At <= since)
        {
            _answers.Dequeue();
        }
    }

    private void FailInput(PendingRequest pending, string message)
    {
        _failedInputs.Add(pending.Request.User);
        if (_failedInputs.Count >= ErrorsBeforeCoolDown)
        {
            StartCoolDown(retryAt: null);
        }

        pending.Fail(new LlmException(message, LlmUsage.Zero, null, isFree: false, isLocal: true));
    }

    private void StartCoolDown(DateTimeOffset? retryAt)
    {
        var now = time.GetUtcNow();
        var wanted = retryAt > now ? retryAt.Value : now + DefaultCoolDown;
        var latest = now + MaxCoolDown;
        var until = wanted < latest ? wanted : latest;
        // Work claimed before the cool-down may still fail, and must not shorten a known limit.
        _coolDownUntil = _coolDownUntil > until ? _coolDownUntil : until;
        _failedInputs.Clear();
        ReleaseUnclaimed("The local worker is cooling down.");
    }

    private void ReleaseUnclaimed(string reason)
    {
        foreach (var pending in _unclaimed)
        {
            pending.Fail(new WorkerUnavailableException(reason));
        }

        _unclaimed.Clear();
    }

    private sealed record Answer(DateTimeOffset At, bool IsFailure, LlmUsage Usage);

    /// <summary>Not thread-safe; used only under the gate of the hub.</summary>
    private sealed class PendingRequest(LlmRequest request)
    {
        // Callers must not continue inside the gate.
        private readonly TaskCompletionSource<LlmResponse> _response = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private ITimer? _deadline;

        public Guid Id { get; } = Guid.NewGuid();
        public LlmRequest Request { get; } = request;
        public Task<LlmResponse> Response => _response.Task;

        /// <summary>Replaces the previous deadline. That one may be firing already, so its action must check the state.</summary>
        public void SetDeadline(TimeProvider time, TimeSpan after, Action expire)
        {
            _deadline?.Dispose();
            _deadline = time.CreateTimer(_ => expire(), null, after, Timeout.InfiniteTimeSpan);
        }

        public void Succeed(LlmResponse response)
        {
            _deadline?.Dispose();
            _response.SetResult(response);
        }

        public void Fail(Exception reason)
        {
            _deadline?.Dispose();
            _response.SetException(reason);
        }

        public void Cancel(CancellationToken ct)
        {
            _deadline?.Dispose();
            _response.SetCanceled(ct);
        }
    }
}
