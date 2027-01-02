using System.Net.Mail;
using CalmNews.Core.Profiles;
using CalmNews.Infrastructure.Data;
using CalmNews.Infrastructure.Pipeline;
using Microsoft.EntityFrameworkCore;

namespace CalmNews.Api.Endpoints;

public static class ProfileEndpoints
{
    private const int MaxNameLength = 100;
    private const int MaxEmailLength = 254;
    private const int LastHour = 23;

    // Enough for one person and a few devices, not for a link that got out.
    private const int MaxInviteUses = 5;

    public static void MapProfiles(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/profile", (HttpContext http) => ToDto(http.CurrentProfile())).AddEndpointFilter(Access.RequireProfile);
        app.MapPut("/api/profile", UpdateAsync).AddEndpointFilter(Access.RequireProfile);
        app.MapDelete("/api/profile", DeleteAsync).AddEndpointFilter(Access.RequireProfile);
        app.MapGet("/api/profile/topics", TopicsAsync).AddEndpointFilter(Access.RequireProfile);
        app.MapDelete("/api/profile/topics", ForgetTopicsAsync).AddEndpointFilter(Access.RequireProfile);
        app.MapPost("/api/profile/open/{key:guid}", OpenAsync);
        app.MapPost("/api/invites/{token}/accept", AcceptAsync);
    }

    private static async Task<IResult> TopicsAsync(HttpContext http, TopicStore topics, CancellationToken ct)
    {
        var levels = await topics.LevelsAsync(http.CurrentProfile().Id, ct);
        return Results.Ok(levels
            .OrderByDescending(l => Math.Abs(l.Value))
            .ThenBy(l => l.Key, StringComparer.Ordinal)
            .Select(l => new TopicLevel(l.Key, l.Value)));
    }

    private static async Task<IResult> ForgetTopicsAsync(string? keyword, HttpContext http, TopicStore topics, CancellationToken ct)
    {
        await topics.ForgetAsync(http.CurrentProfile().Id, keyword, ct);
        return Results.NoContent();
    }

    private static async Task<IResult> AcceptAsync(string token, HttpContext http, CalmDbContext db, TimeProvider time, CancellationToken ct)
    {
        // Opening the invitation again must not replace a profile the reader has already set up.
        if (await Access.FindProfileAsync(http)) return Results.Ok(ToDto(http.CurrentProfile()));
        var used = await db.Invites.Where(i => i.Token == token && i.RevokedAt == null && i.Uses < MaxInviteUses)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.Uses, i => i.Uses + 1), ct);
        if (used == 0) return Results.NotFound();

        var profile = new Profile { Id = Guid.NewGuid(), CreatedAt = time.GetUtcNow() };
        db.Profiles.Add(profile);
        await db.SaveChangesAsync(ct);
        Access.SignIn(http, profile.Id);
        return Results.Ok(ToDto(profile));
    }

    private static async Task<IResult> OpenAsync(Guid key, HttpContext http, CalmDbContext db, CancellationToken ct)
    {
        if (await db.Profiles.SingleOrDefaultAsync(p => p.Id == key, ct) is not { } profile) return Results.NotFound();
        Access.SignIn(http, profile.Id);
        return Results.Ok(ToDto(profile));
    }

    private static async Task<IResult> UpdateAsync(ProfileDto dto, HttpContext http, CalmDbContext db, CancellationToken ct)
    {
        var email = string.IsNullOrWhiteSpace(dto.DigestEmail) ? null : dto.DigestEmail.Trim();
        List<string> errors = [.. dto.Thresholds.Validate()];
        if (email is not null && (email.Length > MaxEmailLength || !MailAddress.TryCreate(email, out var parsed) || parsed.Address != email)) errors.Add("E-mail nemá správný tvar.");
        if (dto.DigestHour is < 0 or > LastHour) errors.Add($"Hodina musí být 0–{LastHour}.");
        if (dto.Name.Length > MaxNameLength) errors.Add($"Jméno může mít nejvýš {MaxNameLength} znaků.");
        if (errors.Count > 0) return Results.BadRequest(string.Join(' ', errors));

        var profile = http.CurrentProfile();
        (profile.Name, profile.Thresholds, profile.DigestEmail, profile.DigestHour) = (dto.Name.Trim(), dto.Thresholds, email, dto.DigestHour);
        await db.SaveChangesAsync(ct);
        return Results.Ok(ToDto(profile));
    }

    private static async Task<IResult> DeleteAsync(HttpContext http, CalmDbContext db, CancellationToken ct)
    {
        db.Profiles.Remove(http.CurrentProfile());
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

    private static ProfileDto ToDto(Profile profile) => new()
    {
        Name = profile.Name,
        Thresholds = profile.Thresholds,
        DigestEmail = profile.DigestEmail,
        DigestHour = profile.DigestHour,
        AccessKey = profile.Id,
    };
}
