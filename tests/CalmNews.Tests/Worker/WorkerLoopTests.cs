using System.Collections.Concurrent;
using System.Net;
using CalmNews.Core;
using CalmNews.Core.Llm;
using CalmNews.Worker;

namespace CalmNews.Tests.Worker;

public sealed class WorkerLoopTests : IDisposable
{
    private static readonly TimeSpan HeartbeatPeriod = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ShutdownLimit = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan DeliveryLimit = TimeSpan.FromMinutes(2);

    // Real time. Nothing waits this long unless the test is about to fail.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private static readonly LlmRequest Triage = new("claude-haiku-5-5", "low", 100, "secret system", "secret user", Schema.Object());
    private static readonly WorkerResult Answer = new(new LlmResponse("end_turn", "secret answer", LlmUsage.Zero, []));

    private readonly RecordingTime _time = new();
    private readonly ConcurrentQueue<string> _log = new();
    private readonly CancellationTokenSource _stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
    private readonly FakeServer _server;

    public WorkerLoopTests() => _server = new FakeServer(_time);

    public void Dispose() => _stop.Dispose();

    [Fact]
    public async Task Claims_only_as_much_as_it_can_run_at_once()
    {
        using var permits = new SemaphoreSlim(0);
        var runner = new FakeRunner(async (_, ct) =>
        {
            await permits.WaitAsync(ct);
            return Answer;
        });
        for (var i = 0; i < 5; i++) _server.Add(Triage);
        var loop = Start(runner, concurrency: 2);

        await Until(() => runner.Started == 2);
        Assert.Equal([2], _server.Claims.Select(c => c.Capacity));
        permits.Release();
        await Until(() => runner.Started == 3);
        Assert.Equal([2, 1], _server.Claims.Select(c => c.Capacity));
        permits.Release(4);
        await Until(() => _server.Results.Count == 5);

        Assert.Equal(2, runner.MostAtOnce);
        await StopAsync(loop);
    }

    [Fact]
    public async Task Heartbeats_continue_while_all_slots_are_busy()
    {
        _server.Add(Triage);
        var runner = new FakeRunner(NeverEnding);
        var loop = Start(runner, concurrency: 1);
        await Until(() => runner.Started == 1);

        for (var beat = 1; beat <= 3; beat++) await PassAsync(HeartbeatPeriod, beat);
        await Until(() => _server.Heartbeats.Count == 3);

        Assert.Single(_server.Claims);
        await StopAsync(loop);
    }

    [Fact]
    public async Task Failed_heartbeat_is_repeated_soon()
    {
        _server.OnHeartbeat = _ =>
            _server.Heartbeats.Count == 1 ? throw new HttpRequestException("down") : Task.CompletedTask;
        var loop = Start(new FakeRunner(Answered));

        await PassAsync(HeartbeatPeriod);
        await PassAsync(TimeSpan.FromSeconds(1));
        await Until(() => _server.Heartbeats.Count == 2);

        await StopAsync(loop);
    }

    [Fact]
    public async Task Heartbeat_without_an_answer_is_given_up_after_ten_seconds()
    {
        _server.OnHeartbeat = ct => _server.Heartbeats.Count == 1 ? Task.Delay(Timeout.Infinite, ct) : Task.CompletedTask;
        var loop = Start(new FakeRunner(Answered));

        await PassAsync(HeartbeatPeriod);
        await PassAsync(TimeSpan.FromSeconds(10));
        await PassAsync(TimeSpan.FromSeconds(1));
        await Until(() => _server.Heartbeats.Count == 2);

        await StopAsync(loop);
    }

    [Fact]
    public async Task Finished_job_is_logged_without_its_content()
    {
        _server.Add(Triage);
        _server.Add(Triage with { Model = "claude-opus-5-6", MaxSearches = 3 });
        var loop = Start(new FakeRunner((_, _) =>
        {
            _time.Advance(TimeSpan.FromSeconds(1.5));
            return Task.FromResult(Answer);
        }));

        await Until(() => _log.Count == 2);
        await StopAsync(loop);

        Assert.Contains("triage claude-haiku-5-5 1.5 s: done", _log);
        Assert.Contains("review claude-opus-5-6 1.5 s: done", _log);
    }

    [Fact]
    public async Task Log_explains_a_limit_but_not_an_error_which_may_quote_the_answer()
    {
        _server.Add(Triage);
        _server.Add(Triage with { User = "limited" });
        var loop = Start(new FakeRunner((request, _) => Task.FromResult(request.User == "limited"
            ? Failed(WorkerFailureKind.Limit, "no such model")
            : Failed(WorkerFailureKind.Error, "secret answer"))));

        await Until(() => _log.Count == 2);
        await StopAsync(loop);

        Assert.Contains("triage claude-haiku-5-5 0.0 s: limit, no such model", _log);
        Assert.Contains("triage claude-haiku-5-5 0.0 s: error", _log);
    }

    [Fact]
    public async Task Result_that_is_no_longer_wanted_does_not_stop_the_loop()
    {
        _server.OnResult = _ => _server.Results.Count > 1;
        _server.Add(Triage);
        var loop = Start(new FakeRunner(Answered), concurrency: 1);
        await Until(() => _log.Count == 1);

        _server.Add(Triage);
        await Until(() => _log.Count == 2);

        Assert.Equal(2, _server.Results.Count);
        Assert.EndsWith("done, but the server no longer wants it", _log.First());
        await StopAsync(loop);
    }

    [Fact]
    public async Task Result_refused_as_invalid_is_not_sent_again()
    {
        _server.OnResult = _ => throw new HttpRequestException("bad", null, HttpStatusCode.BadRequest);
        _server.Add(Triage);
        var loop = Start(new FakeRunner(Answered));

        await Until(() => _log.Count == 1);

        Assert.Single(_server.Results);
        Assert.EndsWith("done, but the server refused the result as invalid", _log.Single());
        await StopAsync(loop);
    }

    [Fact]
    public async Task Unreachable_server_is_retried_with_growing_delays_until_it_answers()
    {
        int[] delays = [1, 2, 4, 8, 16, 32, 60, 60];
        _server.OnClaim = () =>
        {
            // The tenth claim follows a success, so its delay starts from the beginning.
            if (_server.Claims.Count <= delays.Length || _server.Claims.Count == delays.Length + 2) throw new HttpRequestException("down");
        };
        _server.Add(Triage);
        var loop = Start(new FakeRunner(Answered));

        foreach (var (delay, times) in delays.Select((d, i) => (d, delays.Take(i + 1).Count(e => e == d))))
        {
            await PassAsync(TimeSpan.FromSeconds(delay), times);
        }

        await Until(() => _server.Results.Count == 1);
        await PassAsync(TimeSpan.FromSeconds(1), times: 2);
        await Until(() => _server.Claims.Count == delays.Length + 3);

        var claimedAt = _server.Claims.Select(c => c.At).ToList();
        Assert.Equal([.. delays, 0, 1], claimedAt.Zip(claimedAt.Skip(1), (a, b) => (int)(b - a).TotalSeconds));
        await StopAsync(loop);
    }

    [Fact]
    public async Task Http_timeout_is_retried()
    {
        _server.OnClaim = () =>
        {
            if (_server.Claims.Count == 1) throw new TaskCanceledException("timeout");
        };
        var loop = Start(new FakeRunner(Answered));

        await PassAsync(TimeSpan.FromSeconds(1));
        await Until(() => _server.Claims.Count == 2);

        await StopAsync(loop);
    }

    [Fact]
    public async Task Result_gets_through_a_short_outage()
    {
        _server.OnResult = _ => _server.Results.Count > 2 ? true : throw new HttpRequestException("down");
        _server.Add(Triage);
        var loop = Start(new FakeRunner(Answered));

        await PassAsync(TimeSpan.FromSeconds(1));
        await PassAsync(TimeSpan.FromSeconds(2));
        await Until(() => _server.Results.Count == 3 && _log.Last().EndsWith("done"));

        await StopAsync(loop);
    }

    [Fact]
    public async Task Result_is_dropped_after_two_minutes_and_its_slot_is_free_again()
    {
        _server.OnResult = _ => throw new HttpRequestException("down");
        _server.Add(Triage);
        var loop = Start(new FakeRunner(Answered), concurrency: 1);

        await Until(() => _time.TimersOf(TimeSpan.FromSeconds(1)) == 1);
        _time.Advance(DeliveryLimit);
        await Until(() => _server.Claims.Count == 2);

        Assert.EndsWith("done, but the result could not be delivered", _log.Last());
        await StopAsync(loop);
    }

    [Fact]
    public async Task Refused_key_ends_the_loop_and_the_running_calls()
    {
        _server.OnHeartbeat = _ => throw new WorkerSetupException("refused");
        _server.Add(Triage);
        var runner = new FakeRunner(NeverEnding);
        var loop = Start(runner);
        await Until(() => runner.Started == 1);

        await PassAsync(HeartbeatPeriod);

        Assert.Equal("refused", (await Assert.ThrowsAsync<WorkerSetupException>(() => Ended(loop))).Message);
        Assert.Equal(WorkerFailureKind.Stopped, Assert.Single(_server.Results).Result.Failure?.Kind);
    }

    [Fact]
    public async Task Refused_key_on_a_result_ends_the_loop()
    {
        _server.OnResult = _ => throw new WorkerSetupException("refused");
        _server.Add(Triage);

        await Assert.ThrowsAsync<WorkerSetupException>(() => Ended(Start(new FakeRunner(Answered))));
    }

    [Fact]
    public async Task Unsafe_cli_ends_the_loop_after_everything_is_sent_as_stopped()
    {
        var running = _server.Add(Triage);
        var refused = _server.Add(Triage with { User = "unsafe" });
        var loop = Start(new FakeRunner((request, ct) =>
            request.User == "unsafe" ? throw new UnsafeCliException("not logged in") : NeverEnding(request, ct)));

        Assert.Equal("not logged in", (await Assert.ThrowsAsync<UnsafeCliException>(() => Ended(loop))).Message);

        Assert.Equal(new[] { running, refused }.Order(), _server.Results.Select(r => r.Id).Order());
        Assert.All(_server.Results, r => Assert.Equal(WorkerFailureKind.Stopped, r.Result.Failure?.Kind));
    }

    [Fact]
    public async Task Cancellation_sends_stopped_for_running_jobs()
    {
        Guid[] ids = [_server.Add(Triage), _server.Add(Triage)];
        var runner = new FakeRunner(NeverEnding);
        var loop = Start(runner);
        await Until(() => runner.Started == 2);

        await StopAsync(loop);

        Assert.Equal(ids.Order(), _server.Results.Select(r => r.Id).Order());
        Assert.All(_server.Results, r => Assert.Equal(WorkerFailureKind.Stopped, r.Result.Failure?.Kind));
    }

    [Fact]
    public async Task Job_that_arrives_during_the_shutdown_is_not_started_but_sent_as_stopped()
    {
        var id = _server.Add(Triage);
        _server.OnHandOut = _stop.Cancel;
        var runner = new FakeRunner(Answered);

        await Ended(Start(runner));

        Assert.Equal(0, runner.Started);
        var (sentId, result) = Assert.Single(_server.Results);
        Assert.Equal((id, WorkerFailureKind.Stopped), (sentId, result.Failure?.Kind));
    }

    [Theory]
    [InlineData(WorkerFailureKind.Error)]
    [InlineData(WorkerFailureKind.Limit)]
    public async Task Failure_after_the_shutdown_began_is_sent_as_stopped(WorkerFailureKind kind)
    {
        _server.Add(Triage);
        await Ended(Start(new FakeRunner((_, _) =>
        {
            _stop.Cancel();
            return Task.FromResult(Failed(kind, "killed"));
        })));

        Assert.Equal(WorkerFailureKind.Stopped, Assert.Single(_server.Results).Result.Failure?.Kind);
    }

    [Fact]
    public async Task Answer_finished_during_the_shutdown_is_still_sent()
    {
        _server.Add(Triage);
        await Ended(Start(new FakeRunner((_, _) =>
        {
            _stop.Cancel();
            return Task.FromResult(Answer);
        })));

        Assert.Same(Answer, Assert.Single(_server.Results).Result);
    }

    [Fact]
    public async Task Shutdown_does_not_wait_for_the_next_try_to_send_an_answer()
    {
        _server.OnResult = _ => _server.Results.Count > 1 ? true : throw new HttpRequestException("down");
        _server.Add(Triage);
        var loop = Start(new FakeRunner(Answered));
        await Until(() => _time.TimersOf(TimeSpan.FromSeconds(1)) == 1);

        await StopAsync(loop);

        Assert.Equal([Answer, Answer], _server.Results.Select(r => r.Result));
    }

    [Fact]
    public async Task Shutdown_gives_up_on_an_unreachable_server_after_five_seconds()
    {
        _server.OnResult = _ => throw new HttpRequestException("down");
        _server.Add(Triage);
        var runner = new FakeRunner(NeverEnding);
        var loop = Start(runner);
        await Until(() => runner.Started == 1);

        await _stop.CancelAsync();
        await Until(() => _time.TimersOf(TimeSpan.FromSeconds(1)) == 1);
        Assert.False(loop.IsCompleted);
        _time.Advance(ShutdownLimit);

        await Ended(loop);
    }

    [Fact]
    public async Task Server_hears_about_the_stop_after_all_results()
    {
        _server.Add(Triage);
        _server.Add(Triage);
        var runner = new FakeRunner(NeverEnding);
        var loop = Start(runner);
        await Until(() => runner.Started == 2);

        await StopAsync(loop);

        Assert.Equal(["result", "result", "stop"], _server.Calls.TakeLast(3));
        Assert.Single(_server.Calls, "stop");
    }

    [Fact]
    public async Task Server_hears_about_the_stop_of_an_idle_worker()
    {
        var loop = Start(new FakeRunner(Answered));
        await Until(() => _server.Claims.Count == 1);

        await StopAsync(loop);

        Assert.Equal(["claim", "stop"], _server.Calls);
    }

    [Fact]
    public async Task Stop_waits_for_a_heartbeat_on_its_way()
    {
        var arrival = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var isAbandoned = false;
        _server.OnHeartbeat = async ct =>
        {
            await arrival.Task;
            isAbandoned = ct.IsCancellationRequested;
        };
        var loop = Start(new FakeRunner(Answered));
        await PassAsync(HeartbeatPeriod);
        await Until(() => _server.Heartbeats.Count == 1);

        await _stop.CancelAsync();
        Assert.DoesNotContain("stop", _server.Calls);
        arrival.SetResult();
        await Ended(loop);

        Assert.False(isAbandoned);
        Assert.Equal("stop", _server.Calls.Last());
    }

    [Fact]
    public async Task Server_that_refused_the_key_is_not_told_about_the_stop()
    {
        _server.OnClaim = () => throw new WorkerSetupException("refused");

        await Assert.ThrowsAsync<WorkerSetupException>(() => Ended(Start(new FakeRunner(Answered))));

        Assert.DoesNotContain("stop", _server.Calls);
    }

    [Fact]
    public async Task Failing_stop_is_logged_once_and_does_not_change_the_outcome()
    {
        _server.OnStop = () => throw new HttpRequestException("down");
        var loop = Start(new FakeRunner(Answered));

        await StopAsync(loop);

        Assert.Equal("The server could not be told that the worker stopped: down", Assert.Single(_log));
    }

    [Fact]
    public async Task Failing_stop_does_not_hide_why_the_worker_ended()
    {
        _server.OnStop = () => throw new WorkerSetupException("refused");
        _server.Add(Triage);
        var loop = Start(new FakeRunner((_, _) => throw new UnsafeCliException("not logged in")));

        Assert.Equal("not logged in", (await Assert.ThrowsAsync<UnsafeCliException>(() => Ended(loop))).Message);
    }

    [Fact]
    public async Task Unexpected_exception_of_the_runner_is_an_error_and_the_loop_goes_on()
    {
        _server.Add(Triage with { User = "broken" });
        var loop = Start(
            new FakeRunner((request, _) => request.User == "broken" ? throw new InvalidOperationException("broken") : Task.FromResult(Answer)),
            concurrency: 1);
        await Until(() => _server.Results.Count == 1);
        _server.Add(Triage);
        await Until(() => _server.Results.Count == 2);

        Assert.Equal(new WorkerFailure(WorkerFailureKind.Error, "Unexpected InvalidOperationException in the worker."), _server.Results.First().Result.Failure);
        Assert.Same(Answer, _server.Results.Last().Result);
        await StopAsync(loop);
    }

    private static Task<WorkerResult> Answered(LlmRequest request, CancellationToken ct) => Task.FromResult(Answer);

    private static async Task<WorkerResult> NeverEnding(LlmRequest request, CancellationToken ct)
    {
        await Task.Delay(Timeout.Infinite, ct);
        return Answer;
    }

    private static WorkerResult Failed(WorkerFailureKind kind, string message) => new(Failure: new WorkerFailure(kind, message));

    private Task Start(FakeRunner runner, int concurrency = 4) =>
        new WorkerLoop(_server, runner, concurrency, _time, _log.Enqueue).RunAsync(_stop.Token);

    private async Task StopAsync(Task loop)
    {
        await _stop.CancelAsync();
        await Ended(loop);
        Assert.DoesNotContain(_log, line => line.Contains("secret", StringComparison.Ordinal));
    }

    private static Task Ended(Task loop) => loop.WaitAsync(Patience, TestContext.Current.CancellationToken);

    /// <summary>Lets a wait of this length pass, once the loop has started it for the given time.</summary>
    private async Task PassAsync(TimeSpan wait, int times = 1)
    {
        await Until(() => _time.TimersOf(wait) >= times);
        _time.Advance(wait);
    }

    private static async Task Until(Func<bool> condition)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        patience.CancelAfter(Patience);
        while (!condition()) await Task.Delay(1, patience.Token);
    }
}
