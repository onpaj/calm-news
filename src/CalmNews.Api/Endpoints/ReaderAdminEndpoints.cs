using CalmNews.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CalmNews.Api.Endpoints;

public static class ReaderAdminEndpoints
{
    /// <param name="admin">The group which already checks that the caller is an admin.</param>
    public static void MapReaderAdmin(this RouteGroupBuilder admin)
    {
        admin.MapGet("/profiles", ListAsync);
        admin.MapDelete("/profiles/{adminId}", RemoveAsync);
    }

    /// <summary>Selects only what the admin may see, so neither the access key nor the digest e-mail is read.</summary>
    private static async Task<IResult> ListAsync(CalmDbContext db, CancellationToken ct) =>
        Results.Ok(await (
            from profile in db.Profiles
            join invite in db.Invites on profile.InviteToken equals invite.Token into invites
            from invite in invites.DefaultIfEmpty()
            orderby profile.CreatedAt descending
            select new AdminProfileDto
            {
                AdminId = profile.AdminId,
                Name = profile.Name,
                CreatedAt = profile.CreatedAt,
                IsAdmin = profile.IsAdmin,
                InviteToken = profile.InviteToken,
                InviteNote = invite == null ? null : invite.Note,
            }).ToListAsync(ct));

    /// <param name="adminId">A string, so that a malformed value is not found rather than a bad request.</param>
    private static async Task<IResult> RemoveAsync(string adminId, bool? revokeInvite, CalmDbContext db, TimeProvider time, CancellationToken ct)
    {
        if (!Guid.TryParse(adminId, out var id)) return Results.NotFound();
        if (await db.Profiles.SingleOrDefaultAsync(p => p.AdminId == id, ct) is not { } profile) return Results.NotFound();
        if (profile.IsAdmin) return Results.Conflict();

        // One transaction, so that the invitation is not revoked while the reader stays.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (revokeInvite == true && profile.InviteToken is { } token)
            await InviteAdminEndpoints.RevokeInviteAsync(db, token, time.GetUtcNow(), ct);
        db.Profiles.Remove(profile);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Results.NoContent();
    }
}
