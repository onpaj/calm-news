using CalmNews.Core.Llm;
using CalmNews.Infrastructure.Llm;
using Microsoft.Extensions.Time.Testing;

namespace CalmNews.Tests.Llm;

public class WorkerHubTests
{
    private const int RaceRounds = 300;

    private static readonly TimeSpan NoWait = TimeSpan.Zero;

    // Real time, unlike the clock of the hub: a claim that should have ended must fail the test and not hang it.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ClaimDeadline = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan DefaultCoolDown = TimeSpan.FromMinutes(30);
    private static readonly LlmResponse Answer = new("end_turn", "ok", new LlmUsage(1, 2, 0), []);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 9, 1, 6, 0, 0, TimeSpan.Zero));
    private readonly WorkerHub _hub;

    public WorkerHubTests()
    {
        _hub = new WorkerHub(_time, isEnabled: true);
        _hub.Touch();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static LlmRequest Request(string user = "user", int maxSearches = 0) =>
        new("model", "low", 100, "system", user, [], maxSearches);

    private static WorkerResult Failed(WorkerFailureKind kind, DateTimeOffset? retryAt = null) =>
        new(Failure: new WorkerFailure(kind, "reason", retryAt));

    private Task<LlmResponse> Execute(string user = "user") => _hub.ExecuteAsync(Request(user), Ct);

    private async Task<WorkerJob> ClaimOne() => Assert.Single(await _hub.ClaimAsync(1, NoWait, Ct));

    private async Task Fail(string user)
    {
        var call = Execute(user);
        Assert.True(_hub.Complete((await ClaimOne()).Id, Failed(WorkerFailureKind.Error)));
        await Assert.ThrowsAsync<LlmException>(() => call);
    }

    private async Task Succeed(string user)
    {
        var call = Execute(user);
        Assert.True(_hub.Complete((await ClaimOne()).Id, new WorkerResult(Answer)));
        await call;
    }

    [Fact]
    public async Task Load_counts_requests_and_the_answers_of_the_last_minute()
    {
        await Succeed("old");
        _time.Advance(TimeSpan.FromSeconds(60));
        _hub.Touch();
        await Succeed("a");
        await Fail("b");
        _ = Execute("claimed");
        await ClaimOne();
        _ = Execute("unclaimed");

        Assert.Equal(new WorkerLoad(1, 1, new WorkerActivity(2, 1, new LlmUsage(1, 2, 0))), _hub.Load);
    }

    [Fact]
    public async Task Requests_given_back_by_a_stopping_worker_are_not_answers()
    {
        var call = Execute();
        _hub.Complete((await ClaimOne()).Id, Failed(WorkerFailureKind.Stopped));
        await Assert.ThrowsAsync<WorkerUnavailableException>(() => call);

        Assert.Equal(0, _hub.Load.LastMinute.Done);
    }

    [Fact]
    public async Task Worker_in_a_cool_down_is_connected_but_not_available()
    {
        var call = Execute();
        _hub.Complete((await ClaimOne()).Id, Failed(WorkerFailureKind.Limit));
        await Assert.ThrowsAsync<WorkerUnavailableException>(() => call);

        Assert.True(_hub.Status is { IsConnected: true, IsAvailable: false });
    }

    [Fact]
    public async Task Disabled_hub_is_never_available()
    {
        var hub = new WorkerHub(_time, isEnabled: false);
        Assert.False(hub.IsAvailable);

        hub.Touch();

        Assert.False(hub.IsAvailable);
        Assert.False(hub.Status.IsEnabled);
        await Assert.ThrowsAsync<WorkerUnavailableException>(() => hub.ExecuteAsync(Request(), Ct));
    }

    [Fact]
    public async Task Worker_never_seen_is_unavailable()
    {
        var hub = new WorkerHub(_time, isEnabled: true);

        Assert.Equal(new WorkerStatus(true, false, false, null, null), hub.Status);
        await Assert.ThrowsAsync<WorkerUnavailableException>(() => hub.ExecuteAsync(Request(), Ct));
    }

    [Fact]
    public async Task Worker_is_available_for_ninety_seconds_after_it_was_seen()
    {
        var seenAt = _time.GetUtcNow();

        _time.Advance(TimeSpan.FromSeconds(90));
        Assert.Equal(new WorkerStatus(true, true, true, seenAt, null), _hub.Status);

        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.False(_hub.IsAvailable);

        await _hub.ClaimAsync(1, NoWait, Ct);
        Assert.True(_hub.IsAvailable);
    }

    [Fact]
    public async Task Answer_reaches_the_caller_marked_as_local()
    {
        var request = Request();
        var call = _hub.ExecuteAsync(request, Ct);
        var job = await ClaimOne();

        Assert.Same(request, job.Request);
        Assert.True(_hub.Complete(job.Id, new WorkerResult(Answer with { IsLocal = false })));
        Assert.Equal(Answer with { IsLocal = true }, await call);
    }

    [Fact]
    public async Task Error_reaches_the_caller_as_a_paid_for_local_failure()
    {
        var call = Execute();

        _hub.Complete((await ClaimOne()).Id, Failed(WorkerFailureKind.Error));

        var failure = await Assert.ThrowsAsync<LlmException>(() => call);
        Assert.Equal("reason", failure.Message);
        Assert.True(failure.IsLocal);
        Assert.False(failure.IsFree);
        Assert.Equal(LlmUsage.Zero, failure.Usage);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Malformed_result_is_an_error(bool hasBoth)
    {
        var call = Execute();
        var result = hasBoth ? Failed(WorkerFailureKind.Limit) with { Response = Answer } : new WorkerResult();

        Assert.True(_hub.Complete((await ClaimOne()).Id, result));

        Assert.True((await Assert.ThrowsAsync<LlmException>(() => call)).IsLocal);
        Assert.True(_hub.IsAvailable);
    }

    [Fact]
    public async Task Request_is_handed_out_only_once()
    {
        _ = Execute();

        await ClaimOne();

        Assert.Empty(await _hub.ClaimAsync(1, NoWait, Ct));
    }

    [Fact]
    public async Task Claim_returns_at_most_the_capacity_oldest_first()
    {
        _ = Execute("a");
        _ = Execute("b");
        _ = Execute("c");

        var first = await _hub.ClaimAsync(2, NoWait, Ct);
        var second = await _hub.ClaimAsync(2, NoWait, Ct);

        Assert.Equal(["a", "b"], first.Select(j => j.Request.User));
        Assert.Equal(["c"], second.Select(j => j.Request.User));
    }

    [Fact]
    public async Task Claim_waits_for_a_request()
    {
        var claim = _hub.ClaimAsync(1, TimeSpan.FromSeconds(30), Ct);
        _time.Advance(TimeSpan.FromSeconds(29));
        Assert.False(claim.IsCompleted);

        _ = Execute("late");

        Assert.Equal("late", Assert.Single(await claim).Request.User);
    }

    [Fact]
    public async Task Claim_gives_up_after_the_wait()
    {
        var claim = _hub.ClaimAsync(1, TimeSpan.FromSeconds(30), Ct);
        _time.Advance(TimeSpan.FromSeconds(30));

        Assert.Empty(await claim);
    }

    [Fact]
    public async Task Cancelled_claim_takes_nothing()
    {
        using var abort = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var claim = _hub.ClaimAsync(1, TimeSpan.FromSeconds(30), abort.Token);
        await abort.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => claim);

        _ = Execute();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _hub.ClaimAsync(1, NoWait, abort.Token));
        await ClaimOne();
    }

    [Fact]
    public async Task New_claim_ends_the_older_one_and_gets_the_next_request()
    {
        var older = _hub.ClaimAsync(1, TimeSpan.FromSeconds(30), Ct);
        var newer = _hub.ClaimAsync(1, TimeSpan.FromSeconds(30), Ct);

        Assert.Empty(await older.WaitAsync(Patience, Ct));
        Assert.False(newer.IsCompleted);

        _ = Execute("next");

        Assert.Equal("next", Assert.Single(await newer.WaitAsync(Patience, Ct)).Request.User);
    }

    [Fact]
    public async Task Already_cancelled_claim_does_not_end_the_waiting_one()
    {
        var waiting = _hub.ClaimAsync(1, TimeSpan.FromSeconds(30), Ct);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => _hub.ClaimAsync(1, TimeSpan.FromSeconds(30), new CancellationToken(canceled: true)));
        _ = Execute("next");

        Assert.Equal("next", Assert.Single(await waiting.WaitAsync(Patience, Ct)).Request.User);
    }

    [Fact]
    public async Task Stop_ends_a_waiting_claim_and_the_next_claim_gets_the_work()
    {
        var old = _hub.ClaimAsync(1, TimeSpan.FromSeconds(30), Ct);

        _hub.Stop();

        Assert.Empty(await old.WaitAsync(Patience, Ct));
        Assert.False(_hub.IsAvailable);

        var next = _hub.ClaimAsync(1, TimeSpan.FromSeconds(30), Ct);
        _ = Execute("next");
        Assert.Equal("next", Assert.Single(await next.WaitAsync(Patience, Ct)).Request.User);
    }

    [Fact]
    public async Task Request_arriving_while_a_claim_is_replaced_is_never_lost()
    {
        for (var round = 0; round < RaceRounds; round++)
        {
            var (_, hub) = NewHub();
            var older = hub.ClaimAsync(1, TimeSpan.FromSeconds(30), Ct);

            var newer = await Race(
                () => hub.ClaimAsync(1, TimeSpan.FromSeconds(30), Ct), () => _ = hub.ExecuteAsync(Request(), Ct));

            var first = await older.WaitAsync(Patience, Ct);
            if (first.Count == 0)
            {
                Assert.Single(await newer.WaitAsync(Patience, Ct));
                continue;
            }

            Assert.False(newer.IsCompleted);
        }
    }

    [Fact]
    public async Task Unclaimed_request_is_withdrawn_after_a_minute()
    {
        var call = Execute();
        _time.Advance(ClaimDeadline - TimeSpan.FromSeconds(1));
        Assert.False(call.IsCompleted);

        _time.Advance(TimeSpan.FromSeconds(1));

        await Assert.ThrowsAsync<WorkerUnavailableException>(() => call);
        Assert.Empty(await _hub.ClaimAsync(1, NoWait, Ct));
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(3, 10)]
    public async Task Claimed_request_times_out_as_a_paid_for_local_failure(int maxSearches, int minutes)
    {
        var call = _hub.ExecuteAsync(Request(maxSearches: maxSearches), Ct);
        // The time spent in the queue must not shorten the time for the work.
        _time.Advance(TimeSpan.FromSeconds(50));
        await ClaimOne();

        _time.Advance(TimeSpan.FromMinutes(minutes) - TimeSpan.FromSeconds(1));
        Assert.False(call.IsCompleted);
        _time.Advance(TimeSpan.FromSeconds(1));

        var failure = await Assert.ThrowsAsync<LlmException>(() => call);
        Assert.True(failure.IsLocal);
        Assert.False(failure.IsFree);
        Assert.Equal(LlmUsage.Zero, failure.Usage);
    }

    [Fact]
    public async Task Late_result_is_refused()
    {
        var call = Execute();
        var job = await ClaimOne();
        _time.Advance(WorkerLimits.TriageTimeout);

        Assert.False(_hub.Complete(job.Id, new WorkerResult(Answer)));
        await Assert.ThrowsAsync<LlmException>(() => call);
    }

    [Fact]
    public async Task Second_result_is_refused()
    {
        var call = Execute();
        var job = await ClaimOne();

        Assert.True(_hub.Complete(job.Id, new WorkerResult(Answer)));
        Assert.False(_hub.Complete(job.Id, Failed(WorkerFailureKind.Limit)));

        await call;
        Assert.True(_hub.IsAvailable);
        Assert.False(_hub.Complete(Guid.NewGuid(), new WorkerResult(Answer)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancelled_caller_withdraws_its_request(bool isClaimed)
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var call = _hub.ExecuteAsync(Request(), caller.Token);
        var job = isClaimed ? await ClaimOne() : null;

        await caller.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        Assert.Empty(await _hub.ClaimAsync(1, NoWait, Ct));
        if (job is not null)
        {
            Assert.False(_hub.Complete(job.Id, new WorkerResult(Answer)));
        }
    }

    [Fact]
    public async Task Limit_cools_down_until_the_given_time()
    {
        var retryAt = _time.GetUtcNow().AddHours(3);
        var call = Execute();

        _hub.Complete((await ClaimOne()).Id, Failed(WorkerFailureKind.Limit, retryAt));

        await Assert.ThrowsAsync<WorkerUnavailableException>(() => call);
        Assert.Equal(retryAt, _hub.Status.CoolDownUntil);
        await AssertCoolsDownFor(TimeSpan.FromHours(3));
    }

    [Fact]
    public async Task Limit_cools_down_for_at_most_seven_days()
    {
        var call = Execute();

        _hub.Complete((await ClaimOne()).Id, Failed(WorkerFailureKind.Limit, DateTimeOffset.MaxValue));

        await Assert.ThrowsAsync<WorkerUnavailableException>(() => call);
        await AssertCoolsDownFor(TimeSpan.FromDays(7));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(-5)]
    public async Task Limit_without_a_usable_time_cools_down_for_thirty_minutes(int? retryInMinutes)
    {
        DateTimeOffset? retryAt = retryInMinutes is { } minutes ? _time.GetUtcNow().AddMinutes(minutes) : null;
        var call = Execute();

        _hub.Complete((await ClaimOne()).Id, Failed(WorkerFailureKind.Limit, retryAt));

        await Assert.ThrowsAsync<WorkerUnavailableException>(() => call);
        await AssertCoolsDownFor(DefaultCoolDown);
    }

    [Fact]
    public async Task Later_limit_does_not_shorten_the_cool_down()
    {
        var retryAt = _time.GetUtcNow().AddHours(3);
        var calls = new[] { Execute("a"), Execute("b") };
        var jobs = await _hub.ClaimAsync(2, NoWait, Ct);

        _hub.Complete(jobs[0].Id, Failed(WorkerFailureKind.Limit, retryAt));
        _hub.Complete(jobs[1].Id, Failed(WorkerFailureKind.Limit));

        Assert.Equal(retryAt, _hub.Status.CoolDownUntil);
        foreach (var call in calls)
        {
            await Assert.ThrowsAsync<WorkerUnavailableException>(() => call);
        }
    }

    [Fact]
    public async Task Limit_releases_requests_nobody_claimed()
    {
        var claimed = Execute("claimed");
        var unclaimed = Execute("unclaimed");
        var job = await ClaimOne();

        _hub.Complete(job.Id, Failed(WorkerFailureKind.Limit));

        await Assert.ThrowsAsync<WorkerUnavailableException>(() => claimed);
        await Assert.ThrowsAsync<WorkerUnavailableException>(() => unclaimed);
        Assert.Empty(await _hub.ClaimAsync(1, NoWait, Ct));
    }

    [Fact]
    public async Task Stopping_worker_is_unavailable_at_once()
    {
        var calls = new[] { Execute("stopped"), Execute("running"), Execute("unclaimed") };
        var jobs = await _hub.ClaimAsync(2, NoWait, Ct);

        _hub.Complete(jobs[0].Id, Failed(WorkerFailureKind.Stopped));

        Assert.Equal(new WorkerStatus(true, false, false, null, null), _hub.Status);
        await Assert.ThrowsAsync<WorkerUnavailableException>(() => calls[0]);
        await Assert.ThrowsAsync<WorkerUnavailableException>(() => calls[2]);

        // Work already handed out may still be finished, but does not bring the worker back.
        Assert.True(_hub.Complete(jobs[1].Id, new WorkerResult(Answer)));
        await calls[1];
        Assert.False(_hub.IsAvailable);

        _hub.Touch();
        Assert.True(_hub.IsAvailable);
    }

    [Fact]
    public async Task Three_failures_of_different_inputs_start_a_cool_down()
    {
        await Fail("a");
        await Fail("b");
        Assert.True(_hub.IsAvailable);

        // The third one is a timeout, which counts the same as a reported error.
        var third = Execute("c");
        await ClaimOne();
        _time.Advance(WorkerLimits.TriageTimeout - TimeSpan.FromSeconds(1));
        _hub.Touch();
        var unclaimed = Execute("d");
        _time.Advance(TimeSpan.FromSeconds(1));

        await Assert.ThrowsAsync<LlmException>(() => third);
        await Assert.ThrowsAsync<WorkerUnavailableException>(() => unclaimed);
        await AssertCoolsDownFor(DefaultCoolDown);

        await Fail("e");
        Assert.True(_hub.IsAvailable);
    }

    [Fact]
    public async Task Repeated_failure_of_one_input_does_not()
    {
        await Fail("a");
        await Fail("a");
        await Fail("a");
        await Fail("b");

        Assert.True(_hub.IsAvailable);
    }

    [Fact]
    public async Task Success_resets_the_failures()
    {
        await Fail("a");
        await Fail("b");
        await Succeed("c");
        await Fail("d");
        await Fail("e");

        Assert.True(_hub.IsAvailable);
    }

    [Fact]
    public async Task Request_claimed_at_its_deadline_is_either_handed_out_or_withdrawn()
    {
        for (var round = 0; round < RaceRounds; round++)
        {
            var (time, hub) = NewHub();
            var call = hub.ExecuteAsync(Request(), Ct);

            var jobs = await Race(() => hub.ClaimAsync(1, NoWait, Ct).Result, () => time.Advance(ClaimDeadline));

            if (jobs.Count == 0)
            {
                await Assert.ThrowsAsync<WorkerUnavailableException>(() => call);
                continue;
            }

            Assert.True(hub.Complete(jobs[0].Id, new WorkerResult(Answer)));
            Assert.Equal("ok", (await call).Text);
        }
    }

    [Fact]
    public async Task Result_at_the_timeout_is_either_delivered_or_refused()
    {
        for (var round = 0; round < RaceRounds; round++)
        {
            var (time, hub) = NewHub();
            var call = hub.ExecuteAsync(Request(), Ct);
            var job = Assert.Single(await hub.ClaimAsync(1, NoWait, Ct));

            var isAccepted = await Race(
                () => hub.Complete(job.Id, new WorkerResult(Answer)), () => time.Advance(WorkerLimits.TriageTimeout));

            await AssertEnded<LlmException>(call, isAccepted);
        }
    }

    [Fact]
    public async Task Result_during_cancellation_is_either_delivered_or_refused()
    {
        for (var round = 0; round < RaceRounds; round++)
        {
            using var caller = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            var (_, hub) = NewHub();
            var call = hub.ExecuteAsync(Request(), caller.Token);
            var job = Assert.Single(await hub.ClaimAsync(1, NoWait, Ct));

            var isAccepted = await Race(() => hub.Complete(job.Id, new WorkerResult(Answer)), caller.Cancel);

            await AssertEnded<OperationCanceledException>(call, isAccepted);
        }
    }

    [Fact]
    public async Task Stop_releases_every_open_request_and_refuses_late_results()
    {
        var claimed = Execute("claimed");
        var job = await ClaimOne();
        var unclaimed = Execute("unclaimed");

        _hub.Stop();

        await Assert.ThrowsAsync<WorkerUnavailableException>(() => claimed);
        await Assert.ThrowsAsync<WorkerUnavailableException>(() => unclaimed);
        Assert.False(_hub.Complete(job.Id, new WorkerResult(Answer)));
        Assert.Equal(new WorkerStatus(true, false, false, null, null), _hub.Status);
    }

    [Fact]
    public async Task Claim_after_a_stop_connects_the_worker_again()
    {
        _hub.Stop();

        Assert.Empty(await _hub.ClaimAsync(1, NoWait, Ct));

        Assert.True(_hub.IsAvailable);
        await Succeed("user");
    }

    [Fact]
    public async Task Stop_neither_adds_to_the_failures_in_a_row_nor_clears_them()
    {
        await Fail("a");
        await Fail("b");
        var open = Execute("c");
        await ClaimOne();

        _hub.Stop();
        await Assert.ThrowsAsync<WorkerUnavailableException>(() => open);
        _hub.Touch();

        Assert.True(_hub.IsAvailable);
        await Fail("d");
        Assert.False(_hub.IsAvailable);
    }

    [Fact]
    public async Task Result_during_a_stop_is_either_delivered_or_refused()
    {
        for (var round = 0; round < RaceRounds; round++)
        {
            var (_, hub) = NewHub();
            var call = hub.ExecuteAsync(Request(), Ct);
            var job = Assert.Single(await hub.ClaimAsync(1, NoWait, Ct));

            var isAccepted = await Race(() => hub.Complete(job.Id, new WorkerResult(Answer)), hub.Stop);

            await AssertEnded<WorkerUnavailableException>(call, isAccepted);
        }
    }

    private static (FakeTimeProvider Time, WorkerHub Hub) NewHub()
    {
        var time = new FakeTimeProvider();
        var hub = new WorkerHub(time, isEnabled: true);
        hub.Touch();
        return (time, hub);
    }

    /// <summary>Starts both at the same moment, as closely as two threads allow.</summary>
    private static async Task<T> Race<T>(Func<T> contender, Action rival)
    {
        using var start = new Barrier(2);
        var first = Task.Run(() =>
        {
            start.SignalAndWait();
            return contender();
        });
        var second = Task.Run(() =>
        {
            start.SignalAndWait();
            rival();
        });
        await Task.WhenAll(first, second);
        return await first;
    }

    private static async Task AssertEnded<TFailure>(Task<LlmResponse> call, bool isAccepted) where TFailure : Exception
    {
        if (isAccepted)
        {
            Assert.Equal("ok", (await call).Text);
            return;
        }

        await Assert.ThrowsAnyAsync<TFailure>(() => call);
    }

    /// <summary>The worker stays in touch the whole time, so only the cool-down can make it unavailable.</summary>
    private async Task AssertCoolsDownFor(TimeSpan duration)
    {
        _time.Advance(duration - TimeSpan.FromSeconds(1));
        _hub.Touch();
        Assert.False(_hub.IsAvailable);
        await Assert.ThrowsAsync<WorkerUnavailableException>(() => Execute());

        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.True(_hub.IsAvailable);
    }
}
