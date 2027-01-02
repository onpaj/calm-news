using System.Collections.Frozen;
using System.Xml.Linq;
using CalmNews.Core.Triage;
using CalmNews.Infrastructure.Data;
using CalmNews.Infrastructure.Email;
using CalmNews.Infrastructure.Pipeline;
using Microsoft.EntityFrameworkCore;

namespace CalmNews.Api.Endpoints;

public static class EventEndpoints
{
    public const int MaxEvents = 50;
    private const int DefaultEvents = 10;
    private const int FeedDigests = 7;
    private static readonly TimeSpan DefaultPeriod = TimeSpan.FromHours(24);
    private static readonly TimeSpan MaxPeriod = TimeSpan.FromDays(7);

    public static void MapEvents(this IEndpointRouteBuilder app)
    {
        var events = app.MapGroup("/api/events").AddEndpointFilter(Access.RequireProfile);
        events.MapGet("/", ListAsync);
        events.MapGet("/{id:long}", DetailAsync);
        events.MapPut("/{id:long}/read", MarkReadAsync);
        events.MapDelete("/{id:long}/read", UnmarkReadAsync);
        events.MapPost("/{id:long}/preference", PreferAsync);
        app.MapGet("/feed.xml", FeedAsync);
    }

    private static async Task<IResult> ListAsync(
        HttpContext http, EventQuery query, TopicStore topics, TimeProvider time, DateTimeOffset? from, DateTimeOffset? to, string? category,
        double? minSignificance, double? maxSensationalism, string? q, int? limit, bool? includeRead, CancellationToken ct)
    {
        if (category is not null && !TriageCategories.All.Contains(category)) return Results.BadRequest("Neznámá kategorie.");
        var end = to ?? time.GetUtcNow();
        var start = from ?? end - DefaultPeriod;
        if (start > end || end - start > MaxPeriod) return Results.BadRequest($"Období musí mít 0–{MaxPeriod.Days} dní.");

        var profile = http.CurrentProfile();
        var own = profile.Thresholds;
        var thresholds = own with
        {
            MinSignificance = minSignificance ?? own.MinSignificance,
            MaxSensationalism = maxSensationalism ?? own.MaxSensationalism,
        };
        // Someone searching wants to find an event again, read or not.
        var hideRead = includeRead != true && string.IsNullOrWhiteSpace(q);
        var filter = new EventFilter(start, end, thresholds, category, q, hideRead ? profile.Id : null, await topics.LevelsAsync(profile.Id, ct));
        var found = category is null && string.IsNullOrWhiteSpace(q)
            ? await OverviewAsync(query, filter, limit, ct)
            : await query.FindAsync(filter, Math.Clamp(limit ?? DefaultEvents, 1, MaxEvents), ct);
        long[] ids = [.. found.Select(c => c.Id)];
        var read = hideRead ? FrozenSet<long>.Empty : await query.ReadIdsAsync(profile.Id, ids, ct);
        var photos = await query.PhotosAsync(ids, ct);
        var keywords = await topics.KeywordsAsync(ids, ct);
        return Results.Ok(found.Select(c => ListedEventDto.From(
            c, read.Contains(c.Id), photos.GetValueOrDefault(c.Id), keywords.GetValueOrDefault(c.Id, []))));
    }

    /// <summary>Section by section. Only a limit that was asked for shortens it: the sections are capped already.</summary>
    private static async Task<IReadOnlyList<Cluster>> OverviewAsync(EventQuery query, EventFilter filter, int? limit, CancellationToken ct)
    {
        var events = (await query.FindSectionsAsync(filter, new HashSet<long>(), ct)).SelectMany(s => s.Events);
        return [.. limit is { } max ? events.Take(Math.Clamp(max, 1, MaxEvents)) : events];
    }

    private static async Task<IResult> PreferAsync(
        long id, PreferenceDto dto, HttpContext http, TopicStore topics, TimeProvider time, CancellationToken ct)
    {
        int? delta = dto.Direction switch { "more" => 1, "less" => -1, _ => null };
        if (delta is null) return Results.BadRequest("Neznámý směr.");

        var moved = await topics.MoveAsync(http.CurrentProfile().Id, id, delta.Value, time.GetUtcNow(), ct);
        return moved is null ? Results.NotFound() : Results.Ok(moved);
    }

    private static async Task<IResult> DetailAsync(long id, HttpContext http, CalmDbContext db, EventQuery query, CancellationToken ct)
    {
        if (await FindDetailAsync(db, id, ct) is not { } detail) return Results.NotFound();
        detail.IsRead = (await query.ReadIdsAsync(http.CurrentProfile().Id, [id], ct)).Contains(id);
        return Results.Ok(detail);
    }

    public static async Task<EventDetailDto?> FindDetailAsync(CalmDbContext db, long id, CancellationToken ct)
    {
        var cluster = await db.Clusters.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id && c.Significance != null, ct);
        if (cluster is null) return null;

        var articles = await db.Articles.AsNoTracking().Include(a => a.Source).Include(a => a.Score)
            .Where(a => a.ClusterId == id).OrderBy(a => a.PublishedAt).ThenBy(a => a.Id).ToListAsync(ct);
        var review = await db.ClusterReviews.AsNoTracking().Where(r => r.ClusterId == id).OrderByDescending(r => r.CreatedAt).FirstOrDefaultAsync(ct);
        return EventDetailDto.From(cluster, articles, review, EventQuery.PhotoOf(articles));
    }

    private static async Task<IResult> MarkReadAsync(
        long id, ReadMarkDto dto, HttpContext http, CalmDbContext db, TimeProvider time, CancellationToken ct)
    {
        if (dto.Verdict is { } verdict && !Enum.IsDefined(verdict)) return Results.BadRequest("Neznámé hodnocení.");
        var profileId = http.CurrentProfile().Id;
        var label = dto.Verdict?.ToString();
        var now = time.GetUtcNow();
        // One statement: concurrent requests cannot collide, and a missing event needs no second query.
        var saved = await db.Database.ExecuteSqlAsync($"""
            INSERT INTO event_reads (profile_id, cluster_id, verdict, read_at)
            SELECT {profileId}, id, {label}::text, {now} FROM clusters WHERE id = {id} AND significance IS NOT NULL
            ON CONFLICT (profile_id, cluster_id) DO UPDATE SET verdict = excluded.verdict, read_at = excluded.read_at
            """, ct);
        return saved == 0 ? Results.NotFound() : Results.NoContent();
    }

    private static async Task<IResult> UnmarkReadAsync(long id, HttpContext http, CalmDbContext db, CancellationToken ct)
    {
        var profileId = http.CurrentProfile().Id;
        await db.EventReads.Where(r => r.ProfileId == profileId && r.ClusterId == id).ExecuteDeleteAsync(ct);
        return Results.NoContent();
    }

    /// <summary>The same events as the daily digests, for RSS readers, which cannot send a cookie.</summary>
    private static async Task<IResult> FeedAsync(Guid profile, CalmDbContext db, EventQuery query, IConfiguration config, CancellationToken ct)
    {
        var digests = await db.Digests.AsNoTracking().Where(d => d.ProfileId == profile).OrderByDescending(d => d.Date).Take(FeedDigests).ToListAsync(ct);
        if (digests.Count == 0 && !await db.Profiles.AnyAsync(p => p.Id == profile, ct)) return Results.NotFound();

        var baseUrl = (config["BaseUrl"] ?? "").TrimEnd('/');
        var events = (await query.ByIdsAsync([.. digests.SelectMany(d => d.ClusterIds)], ct)).ToDictionary(c => c.Id);
        var items = digests.SelectMany(d => d.ClusterIds.Where(events.ContainsKey).Select(id => new XElement("item",
            new XElement("title", events[id].NeutralTitle),
            new XElement("link", $"{baseUrl}/udalost/{id}"),
            new XElement("guid", new XAttribute("isPermaLink", "false"), $"calm-news-{id}"),
            new XElement("pubDate", d.CreatedAt.ToString("R")),
            new XElement("description", $"{events[id].Summary} ({DigestEmail.Label(events[id])})"))));
        var xml = new XElement("rss", new XAttribute("version", "2.0"), new XElement("channel",
            new XElement("title", "calm-news"), new XElement("link", baseUrl + "/"),
            new XElement("description", "Denní přehled zpráv bez senzací"), new XElement("language", "cs"), items));
        return Results.Text("""<?xml version="1.0" encoding="utf-8"?>""" + "\n" + xml, "application/rss+xml; charset=utf-8");
    }
}
