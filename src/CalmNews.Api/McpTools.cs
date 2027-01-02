using System.ComponentModel;
using CalmNews.Api.Endpoints;
using CalmNews.Infrastructure.Data;
using CalmNews.Infrastructure.Pipeline;
using ModelContextProtocol.Server;

namespace CalmNews.Api;

[McpServerToolType]
public class McpTools(IHttpContextAccessor accessor, EventQuery query, TopicStore topics, CalmDbContext db, TimeProvider time)
{
    private const int MaxDays = 7;
    private const int HoursPerDay = 24;

    [McpServerTool(Name = "top_events", ReadOnly = true)]
    [Description("The most significant events of the last hours, by the thresholds and topic preferences of the reader's profile. Texts are in Czech.")]
    public Task<List<EventSummaryDto>> TopEvents(
        [Description("How many hours back, 1–168")] int hours = HoursPerDay, [Description("Number of events, 1–50")] int limit = 10, CancellationToken ct = default) =>
        FindAsync(hours, null, limit, ct);

    [McpServerTool(Name = "search_events", ReadOnly = true)]
    [Description("Searches events by text in the title, the summary and the keywords. Respects the thresholds and topic preferences of the reader's profile. Texts are in Czech.")]
    public Task<List<EventSummaryDto>> SearchEvents(
        [Description("Text to find, in Czech, ideally the stem of a word")] string text, [Description("How many days back, 1–7")] int days = MaxDays,
        [Description("Number of events, 1–50")] int limit = 10, CancellationToken ct = default) =>
        FindAsync(Math.Clamp(days, 1, MaxDays) * HoursPerDay, text, limit, ct);

    [McpServerTool(Name = "get_event", ReadOnly = true)]
    [Description("Detail of an event: the verdict, claims with their verification status, context, keywords and links to the source articles. Texts are in Czech.")]
    public Task<EventDetailDto?> GetEvent([Description("Event id")] long id, CancellationToken ct = default) =>
        EventEndpoints.FindDetailAsync(db, id, ct);

    private async Task<List<EventSummaryDto>> FindAsync(int hours, string? text, int limit, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var from = now.AddHours(-Math.Clamp(hours, 1, MaxDays * HoursPerDay));
        var profile = accessor.HttpContext!.CurrentProfile();
        var filter = new EventFilter(from, now, profile.Thresholds, Text: text, TopicLevels: await topics.LevelsAsync(profile.Id, ct));
        var found = await query.FindAsync(filter, Math.Clamp(limit, 1, EventEndpoints.MaxEvents), ct);
        var photos = await query.PhotosAsync([.. found.Select(c => c.Id)], ct);
        return [.. found.Select(c => EventSummaryDto.From(c, photos.GetValueOrDefault(c.Id)))];
    }
}
