using CalmNews.Core.Llm;
using CalmNews.Worker;

namespace CalmNews.Tests.Worker;

public class StatsTests
{
    private static readonly WorkerStats Stats = new(
        new DateTimeOffset(2027, 1, 1, 18, 9, 0, TimeSpan.Zero), IsConnected: true, CoolDownUntil: null, ApiFallback: true,
        new WorkerActivity(12, 1, new LlmUsage(34_000, 9_000, 0)), new QueueStats(40, 7, 3, 2, 4),
        [
            new StageStats("triage-local", 1_500, 3_000, new LlmUsage(523_449, 161_245, 0), 0.13m, IsLocal: true),
            new StageStats("review", 2, 10, new LlmUsage(117_453, 6_941, 7), 0.68m, IsLocal: false),
            new StageStats("embedding", 8, null, new LlmUsage(114_831, 0, 0), 0.02m, IsLocal: false),
        ]);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Render(WorkerStats stats) => string.Join('\n', StatsPanel.Render(stats, "calm.test", TimeZoneInfo.Utc));

    [Fact]
    public void Shows_the_last_minute_the_queue_and_the_costs()
    {
        var text = Render(Stats);

        Assert.Contains("calm.test  18:09:00", text);
        Assert.Contains("12 requests (1 failed), tokens 34,000 in / 9,000 out", text);
        Assert.Contains("4 running, 2 waiting", text);
        Assert.Contains("40 articles to score, 3 events to review, 7 articles being prepared", text);
        Assert.Matches(@"triage-local +1,500 / 3,000 +\[#####\.\.\.\.\.\] +523,449 +161,245 +0\.13", text);
        Assert.Contains("Paid API     0.70 USD today", text);
        Assert.Contains("Worker       0.13 USD today", text);
    }

    [Fact]
    public void Paid_stages_are_off_without_the_fallback_but_embeddings_are_not()
    {
        var text = Render(Stats with { ApiFallback = false });

        Assert.Matches(@"review +2 / +off", text);
        Assert.Matches(@"embedding +8 / +-", text);
    }

    [Fact]
    public void Unknown_price_is_not_shown_as_zero() =>
        Assert.Contains("Paid API     ? USD", Render(Stats with { Today = [Stats.Today[1] with { CostUsd = null }] }));

    [Fact]
    public void Says_whether_the_worker_works()
    {
        Assert.Contains("Worker       connected", Render(Stats));
        Assert.Contains("Worker       not connected", Render(Stats with { IsConnected = false }));
        Assert.Contains("Worker       paused until 1 Jan 18:39", Render(Stats with { CoolDownUntil = Stats.Now.AddMinutes(30) }));
    }

    [Fact]
    public async Task Redirected_output_is_plain_and_written_once()
    {
        var output = new StringWriter();

        await new StatsMonitor(_ => Task.FromResult(Stats), "calm.test", output, isLive: false, TimeProvider.System).RunAsync(Ct);

        Assert.Contains("12 requests", output.ToString());
        Assert.DoesNotContain('\e', output.ToString());
    }

    [Fact]
    public async Task Outage_keeps_the_last_numbers_and_says_they_are_old()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var time = new RecordingTime();
        var output = new StringWriter();
        var calls = 0;
        var monitor = new StatsMonitor(
            _ => ++calls == 1 ? Task.FromResult(Stats) : throw new HttpRequestException("down"), "calm.test", output, isLive: true, time);

        var run = monitor.RunAsync(stop.Token);
        time.Advance(TimeSpan.FromSeconds(2));
        while (calls < 2) await Task.Delay(10, Ct);
        await stop.CancelAsync();
        await run;

        var lastScreen = output.ToString().Split("\e[H")[^1];
        Assert.Contains("12 requests", lastScreen);
        Assert.Contains("NOT UP TO DATE, the server cannot be used: down", lastScreen);
    }
}
