using System.Globalization;
using CalmNews.Core.Llm;

namespace CalmNews.Worker;

/// <summary>Turns the statistics into lines for the terminal.</summary>
internal static class StatsPanel
{
    private const int BarWidth = 10;

    public static IReadOnlyList<string> Render(WorkerStats stats, string server, TimeZoneInfo zone)
    {
        var (minute, queue) = (stats.LastMinute, stats.Queue);
        return
        [
            $"calm-news  {server}  {Clock(stats.Now, zone)}",
            $"Worker       {State(stats, zone)}",
            "",
            $"Last minute  {Number(minute.Done)} requests ({Number(minute.Failed)} failed), "
                + $"tokens {Number(minute.Usage.InputTokens)} in / {Number(minute.Usage.OutputTokens)} out",
            $"Now          {Number(queue.Running)} running, {Number(queue.Unclaimed)} waiting for the worker",
            $"Queue        {Number(queue.Unscored)} articles to score, {Number(queue.DueReviews)} events to review, "
                + $"{Number(queue.Preparing)} articles being prepared",
            "",
            Row("Today (UTC)", "calls", "limit", "", "tokens in", "tokens out", "USD"),
            .. stats.Today.Select(stage => Describe(stage, stats.ApiFallback)),
            "",
            $"Paid API     {Total(stats, isLocal: false)}",
            $"Worker       {Total(stats, isLocal: true)} at API prices, covered by the subscription",
        ];
    }

    private static string State(WorkerStats stats, TimeZoneInfo zone) => stats switch
    {
        { CoolDownUntil: { } until } => "paused until " + TimeZoneInfo.ConvertTime(until, zone).ToString("d MMM HH:mm", CultureInfo.InvariantCulture),
        { IsConnected: true } => "connected",
        _ => "not connected",
    };

    private static string Describe(StageStats stage, bool apiFallback)
    {
        // Embeddings have no ceiling and always use the API.
        var isOff = stage is { IsLocal: false, MaxCalls: not null } && !apiFallback;
        var limit = isOff ? "off" : stage.MaxCalls is { } max ? Number(max) : "-";
        var bar = isOff || stage.MaxCalls is not { } ceiling ? "" : Bar(stage.Calls, ceiling);
        return Row(stage.Stage, Number(stage.Calls), limit, bar,
            Number(stage.Usage.InputTokens), Number(stage.Usage.OutputTokens), Usd(stage.CostUsd));
    }

    private static string Row(string name, string calls, string limit, string bar, string input, string output, string usd) =>
        $"{name,-13}{calls,7} /{limit,6}  {bar,-(BarWidth + 2)}{input,12}{output,12}{usd,9}";

    private static string Bar(int calls, int max)
    {
        var filled = max <= 0 ? BarWidth : (int)Math.Min(BarWidth, (long)calls * BarWidth / max);
        return $"[{new string('#', filled)}{new string('.', BarWidth - filled)}]";
    }

    private static string Total(WorkerStats stats, bool isLocal)
    {
        var costs = stats.Today.Where(s => s.IsLocal == isLocal).Select(s => s.CostUsd).ToList();
        return $"{Usd(costs.Contains(null) ? null : costs.Sum())} USD today";
    }

    private static string Clock(DateTimeOffset at, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(at, zone).ToString("HH:mm:ss", CultureInfo.InvariantCulture);

    private static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    private static string Usd(decimal? value) => value?.ToString("0.00", CultureInfo.InvariantCulture) ?? "?";
}
