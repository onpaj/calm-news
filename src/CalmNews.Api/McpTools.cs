using System.ComponentModel;
using CalmNews.Api.Endpoints;
using CalmNews.Infrastructure.Data;
using CalmNews.Infrastructure.Pipeline;
using ModelContextProtocol.Server;

namespace CalmNews.Api;

[McpServerToolType]
public class McpTools(IHttpContextAccessor accessor, EventQuery query, CalmDbContext db, TimeProvider time)
{
    private const int MaxDays = 7;
    private const int HoursPerDay = 24;

    [McpServerTool(Name = "top_events", ReadOnly = true)]
    [Description("Nejvýznamnější události za poslední hodiny podle prahů profilu čtenáře.")]
    public Task<List<EventSummaryDto>> TopEvents(
        [Description("Kolik hodin zpět, 1–168")] int hours = HoursPerDay, [Description("Počet událostí, 1–50")] int limit = 10, CancellationToken ct = default) =>
        FindAsync(hours, null, limit, ct);

    [McpServerTool(Name = "search_events", ReadOnly = true)]
    [Description("Hledá události podle textu v titulku, shrnutí a klíčových slovech. Respektuje prahy profilu čtenáře.")]
    public Task<List<EventSummaryDto>> SearchEvents(
        [Description("Hledaný text, nejlépe základ slova")] string text, [Description("Kolik dní zpět, 1–7")] int days = MaxDays,
        [Description("Počet událostí, 1–50")] int limit = 10, CancellationToken ct = default) =>
        FindAsync(Math.Clamp(days, 1, MaxDays) * HoursPerDay, text, limit, ct);

    [McpServerTool(Name = "get_event", ReadOnly = true)]
    [Description("Detail události: verdikt, tvrzení se stavem ověření, kontext a odkazy na zdrojové články.")]
    public Task<EventDetailDto?> GetEvent([Description("Id události")] long id, CancellationToken ct = default) =>
        EventEndpoints.FindDetailAsync(db, id, ct);

    private async Task<List<EventSummaryDto>> FindAsync(int hours, string? text, int limit, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var from = now.AddHours(-Math.Clamp(hours, 1, MaxDays * HoursPerDay));
        var found = await query.FindAsync(
            new EventFilter(from, now, accessor.HttpContext!.CurrentProfile().Thresholds, Text: text),
            Math.Clamp(limit, 1, EventEndpoints.MaxEvents), ct);
        return [.. found.Select(EventSummaryDto.From)];
    }
}
