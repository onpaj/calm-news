using CalmNews.Core;
using CalmNews.Core.Profiles;
using CalmNews.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace CalmNews.Tests.Integration;

public sealed class AdminMigrationTests(Postgres postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private CalmDbContext NewContext()
    {
        var options = new DbContextOptionsBuilder<CalmDbContext>();
        CalmDbContext.Configure(options, postgres.NewDatabase());
        return new CalmDbContext(options.Options);
    }

    [Fact]
    public async Task Migration_gives_existing_profiles_distinct_admin_ids_and_no_origin()
    {
        await using var db = NewContext();
        await db.GetService<IMigrator>().MigrateAsync("TopicPreferences", Ct);
        var thresholds = CoreJson.Serialize(new Thresholds());
        foreach (var id in new[] { Guid.NewGuid(), Guid.NewGuid() })
        {
            await db.Database.ExecuteSqlAsync(
                $"insert into profiles (id, name, thresholds, digest_hour, created_at) values ({id}, '', {thresholds}::jsonb, 7, now())", Ct);
        }

        await db.Database.ExecuteSqlAsync($"insert into invites (token, note, created_at, uses) values ('stara', '', now(), 1)", Ct);

        await db.Database.MigrateAsync(Ct);

        var profiles = await db.Profiles.ToListAsync(Ct);
        Assert.Equal(2, profiles.Select(p => p.AdminId).Where(id => id != Guid.Empty).Distinct().Count());
        Assert.All(profiles, p =>
        {
            Assert.False(p.IsAdmin);
            Assert.Null(p.InviteToken);
        });
        var invite = await db.Invites.SingleAsync(Ct);
        Assert.Null(invite.Email);
        Assert.Null(invite.SentAt);
    }

    [Fact]
    public async Task Deleted_invitation_row_leaves_its_profile_without_an_origin()
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(Ct);
        db.Invites.Add(new Invite { Token = "pozvanka" });
        db.Profiles.Add(new Profile { Id = Guid.NewGuid(), InviteToken = "pozvanka" });
        await db.SaveChangesAsync(Ct);

        await db.Invites.ExecuteDeleteAsync(Ct);

        var profile = await db.Profiles.AsNoTracking().SingleAsync(Ct);
        Assert.Null(profile.InviteToken);
    }

    [Fact]
    public async Task New_profile_gets_an_admin_id_of_its_own()
    {
        await using var db = NewContext();
        await db.Database.MigrateAsync(Ct);
        Profile[] profiles = [new() { Id = Guid.NewGuid() }, new() { Id = Guid.NewGuid() }];
        db.Profiles.AddRange(profiles);

        await db.SaveChangesAsync(Ct);

        Assert.All(profiles, p => Assert.NotEqual(Guid.Empty, p.AdminId));
        Assert.NotEqual(profiles[0].AdminId, profiles[1].AdminId);
    }
}
