using System.Security.Cryptography;
using Azure;
using CalmNews.Infrastructure.Data;
using CalmNews.Infrastructure.Email;
using Microsoft.EntityFrameworkCore;

namespace CalmNews.Api.Endpoints;

public static class InviteAdminEndpoints
{
    private const int TokenBytes = 18;
    private const int MaxNoteLength = 100;
    private const string SendTimeoutSetting = "Email:InviteSendTimeoutSeconds";
    private const int DefaultSendTimeoutSeconds = 10;

    private record Services(CalmDbContext Db, TimeProvider Time, InviteEmail Email, IEmailSender Sender, IConfiguration Config, ILoggerFactory Loggers);

    /// <param name="admin">The group which already checks that the caller is an admin.</param>
    public static void MapInviteAdmin(this RouteGroupBuilder admin)
    {
        admin.MapGet("/invites", ListAsync);
        admin.MapPost("/invites", CreateAsync);
        admin.MapPost("/invites/{token}/send", SendAgainAsync);
        admin.MapDelete("/invites/{token}", RevokeAsync);
    }

    private static async Task<IResult> ListAsync(CalmDbContext db, InviteEmail email, CancellationToken ct)
    {
        var invites = await db.Invites.AsNoTracking().OrderByDescending(i => i.CreatedAt).ToListAsync(ct);
        return Results.Ok(invites.Select(i => InviteDto.From(i, email.Url(i.Token))));
    }

    private static async Task<IResult> CreateAsync(CreateInviteDto dto, [AsParameters] Services services, CancellationToken ct)
    {
        var note = dto.Note?.Trim() ?? "";
        var address = string.IsNullOrWhiteSpace(dto.Email) ? null : dto.Email.Trim();
        if (note.Length > MaxNoteLength) return Results.BadRequest($"Poznámka může mít nejvýš {MaxNoteLength} znaků.");
        if (address is not null && !EmailAddress.IsValid(address)) return Results.BadRequest("E-mail nemá správný tvar.");

        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(TokenBytes));
        var invite = new Invite { Token = token, Note = note, Email = address, CreatedAt = services.Time.GetUtcNow() };
        services.Db.Invites.Add(invite);
        await services.Db.SaveChangesAsync(ct);
        return Results.Ok(address is null
            ? InviteDto.From(invite, services.Email.Url(token))
            : await SendAsync(invite, address, services, ct));
    }

    private static async Task<IResult> SendAgainAsync(string token, [AsParameters] Services services, CancellationToken ct)
    {
        if (await services.Db.Invites.SingleOrDefaultAsync(i => i.Token == token, ct) is not { } invite) return Results.NotFound();
        if (invite.Email is not { } address || invite.RevokedAt is not null || invite.Uses >= Invite.MaxUses) return Results.Conflict();
        return Results.Ok(await SendAsync(invite, address, services, ct));
    }

    /// <summary>A failure is an answer, not an error: the invitation exists and its link can be copied.</summary>
    private static async Task<InviteDto> SendAsync(Invite invite, string address, Services services, CancellationToken ct)
    {
        var url = services.Email.Url(invite.Token);
        // The e-mail client waits out a rate limit before it retries, which can take minutes.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(services.Config.GetValue(SendTimeoutSetting, DefaultSendTimeoutSeconds)));
        try
        {
            await services.Sender.SendAsync(address, services.Email.Render(invite.Token), timeout.Token);
        }
        catch (Exception error) when (!ct.IsCancellationRequested)
        {
            LogFailure(services.Loggers, error, address, invite.Token);
            return InviteDto.From(invite, url, isSent: false);
        }

        invite.SentAt = services.Time.GetUtcNow();
        // The e-mail is gone, so the time is recorded even if the caller has stopped waiting.
        await services.Db.SaveChangesAsync(CancellationToken.None);
        return InviteDto.From(invite, url, isSent: true);
    }

    /// <summary>Without the exception object, whose inner errors could hold the address.</summary>
    private static void LogFailure(ILoggerFactory loggers, Exception error, string address, string token)
    {
        var logger = loggers.CreateLogger(typeof(InviteAdminEndpoints));
        // The message of the service can quote its answer, which may hold the address in a form no replacing finds.
        if (error is RequestFailedException failure)
        {
            logger.LogWarning("Invitation e-mail was not sent: {ErrorType}: status {Status}, error code {ErrorCode}",
                error.GetType().Name, failure.Status, failure.ErrorCode);
            return;
        }

        var message = error.Message
            .Replace(address, "[address]", StringComparison.OrdinalIgnoreCase)
            .Replace(token, "[token]", StringComparison.OrdinalIgnoreCase);
        logger.LogWarning("Invitation e-mail was not sent: {ErrorType}: {ErrorMessage}", error.GetType().Name, message);
    }

    private static async Task<IResult> RevokeAsync(string token, CalmDbContext db, TimeProvider time, CancellationToken ct) =>
        await RevokeInviteAsync(db, token, time.GetUtcNow(), ct) ? Results.NoContent() : Results.NotFound();

    /// <summary>Also erases the address. False when there is no such invitation left to revoke.</summary>
    internal static async Task<bool> RevokeInviteAsync(CalmDbContext db, string token, DateTimeOffset now, CancellationToken ct) =>
        await db.Invites.Where(i => i.Token == token && i.RevokedAt == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(i => i.RevokedAt, now)
                .SetProperty(i => i.Email, (string?)null), ct) == 1;
}
