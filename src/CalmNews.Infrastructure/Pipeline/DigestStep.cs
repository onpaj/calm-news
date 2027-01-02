using CalmNews.Infrastructure.Data;
using CalmNews.Infrastructure.Email;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CalmNews.Infrastructure.Pipeline;

public class DigestStep(
    CalmDbContext db, EventQuery events, TopicStore topics, IEmailSender sender, DigestEmail email, TimeProvider time, ILogger<DigestStep> logger)
{
    public static readonly TimeZoneInfo Prague = TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague");
    private static readonly TimeSpan Period = TimeSpan.FromHours(24);

    public async Task RunAsync(CancellationToken ct)
    {
        var local = TimeZoneInfo.ConvertTime(time.GetUtcNow(), Prague);
        var today = DateOnly.FromDateTime(local.DateTime);
        var profiles = await db.Profiles.Where(p => p.DigestHour <= local.Hour).ToListAsync(ct);
        foreach (var profile in profiles)
        {
            try
            {
                await DeliverAsync(profile, today, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // One bad address must not keep the digest from the others; the next run tries again.
                logger.LogError(PipelineEvents.StepFailed, e, "Digest for profile created {Created} failed", profile.CreatedAt);
                db.ChangeTracker.Clear();
            }
        }
    }

    private async Task DeliverAsync(Profile profile, DateOnly today, CancellationToken ct)
    {
        var digest = await db.Digests.SingleOrDefaultAsync(d => d.ProfileId == profile.Id && d.Date == today, ct)
            ?? await CreateAsync(profile, today, ct);
        if (digest.SentAt is not null || string.IsNullOrEmpty(profile.DigestEmail) || digest.ClusterIds.Length == 0) return;

        // The digest counts as seen once it is sent, so nothing stored in it may be left out here.
        var sections = EventQuery.Sections(await events.ByIdsAsync(digest.ClusterIds, ct), profile.Thresholds.CategoryOrder, int.MaxValue);
        var content = email.Render(today, sections);
        await sender.SendAsync(profile.DigestEmail, content, ct);
        digest.SentAt = time.GetUtcNow();
        await db.SaveChangesAsync(ct);
    }

    private async Task<Digest> CreateAsync(Profile profile, DateOnly today, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        // Events of a digest that should have been e-mailed but never was have not been seen.
        var hasEmail = !string.IsNullOrEmpty(profile.DigestEmail);
        var seen = (await db.Digests.Where(d => d.ProfileId == profile.Id && (!hasEmail || d.SentAt != null)).Select(d => d.ClusterIds).ToListAsync(ct))
            .SelectMany(ids => ids).ToHashSet();
        var filter = new EventFilter(now - Period, now, profile.Thresholds, TopicLevels: await topics.LevelsAsync(profile.Id, ct));
        var sections = await events.FindSectionsAsync(filter, seen, ct);
        var digest = new Digest
        {
            ProfileId = profile.Id,
            Date = today,
            CreatedAt = now,
            ClusterIds = [.. sections.SelectMany(s => s.Events).Select(c => c.Id)],
        };
        db.Digests.Add(digest);
        await db.SaveChangesAsync(ct);
        return digest;
    }
}
