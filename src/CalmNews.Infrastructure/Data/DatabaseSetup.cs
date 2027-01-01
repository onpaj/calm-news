using CalmNews.Core;
using CalmNews.Infrastructure.Feeds;
using Microsoft.EntityFrameworkCore;

namespace CalmNews.Infrastructure.Data;

public static class DatabaseSetup
{
    /// <summary>Applies migrations and adds new sources. Settings changed in the database are left alone.</summary>
    public static async Task PrepareAsync(CalmDbContext db, string sourcesPath, CancellationToken ct)
    {
        await db.Database.MigrateAsync(ct);

        var wanted = CoreJson.Parse<List<FeedSource>>(await File.ReadAllTextAsync(sourcesPath, ct));
        var known = await db.Sources.Select(s => s.FeedUrl).ToListAsync(ct);
        db.Sources.AddRange(wanted.Where(s => !known.Contains(s.FeedUrl)).Select(s => new Source
        {
            Name = s.Name,
            FeedUrl = s.FeedUrl,
            Language = s.Language,
            Weight = s.Weight,
            HasTinyImages = s.HasTinyImages,
        }));
        await db.SaveChangesAsync(ct);
    }
}
