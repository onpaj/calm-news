using System.Security.Cryptography;
using CalmNews.Infrastructure.Data;
using CalmNews.Infrastructure.Llm;
using CalmNews.Infrastructure.Pipeline;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CalmNews.Api.Endpoints;

public static class AdminEndpoints
{
    private const int TokenBytes = 18;

    public static void MapAdmin(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/admin").AddEndpointFilter(Access.RequireAdmin);
        admin.MapGet("/status", StatusAsync);
        admin.MapPost("/jobs/{name}", RunJob);
        admin.MapPost("/invites", CreateInviteAsync);
        admin.MapDelete("/invites/{token}", RevokeInviteAsync);
        // Outside the group: an admin profile must not be able to make other admins.
        app.MapPut("/api/admin/admins", SetAdminAsync).AddEndpointFilter(Access.RequireAdminKey);
    }

    private static async Task<IResult> SetAdminAsync(SetAdminDto dto, CalmDbContext db, CancellationToken ct)
    {
        if (dto.IsAdmin is not { } isAdmin) return Results.BadRequest("isAdmin is required.");

        var updated = await db.Profiles.Where(p => p.Id == dto.AccessKey)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.IsAdmin, isAdmin), ct);
        return updated == 1 ? Results.NoContent() : Results.NotFound();
    }

    /// <summary>Starts a scheduled job now, for example after a deployment.</summary>
    private static IResult RunJob(string name, IServiceProvider services)
    {
        if (!Jobs.Names.Contains(name) || services.GetService<IRecurringJobManager>() is not { } jobs) return Results.NotFound();
        jobs.Trigger(name);
        return Results.Accepted();
    }

    private static async Task<IResult> StatusAsync(CalmDbContext db, TimeProvider time,
        IOptions<PipelineOptions> options, WorkerHub hub, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var dayAgo = now.AddHours(-24);
        return Results.Ok(new
        {
            Now = now,
            Articles = await db.Articles.GroupBy(a => a.Status).Select(g => new { Status = g.Key, Count = g.Count() }).ToListAsync(ct),
            ArticlesLastDay = await db.Articles.CountAsync(a => a.FetchedAt >= dayAgo, ct),
            EventsLastDay = await db.Clusters.CountAsync(c => c.LastArticleAt >= dayAgo, ct),
            ReviewedLastDay = await db.Clusters.CountAsync(c => c.ReviewedAt >= dayAgo, ct),
            Limits = new
            {
                options.Value.MaxReviewsPerDay,
                options.Value.MaxTriagesPerDay,
                options.Value.ReviewModel,
                options.Value.TriageModel,
                options.Value.ApiFallback,
                options.Value.MaxLocalReviewsPerDay,
                options.Value.MaxLocalTriagesPerDay,
            },
            Worker = hub.Status,
            UsageToday = await db.LlmUsage.AsNoTracking().Where(u => u.Day == today).ToListAsync(ct),
            Sources = await db.Sources.OrderBy(s => s.Name)
                .Select(s => new { s.Name, s.Enabled, s.Weight, s.LastFetchedAt, s.LastError, s.ErrorsInRow, s.SkipUntil }).ToListAsync(ct),
        });
    }

    private static async Task<IResult> CreateInviteAsync(
        CreateInviteDto dto, CalmDbContext db, TimeProvider time, IConfiguration config, CancellationToken ct)
    {
        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(TokenBytes));
        db.Invites.Add(new Invite { Token = token, Note = dto.Note, CreatedAt = time.GetUtcNow() });
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { Token = token, Url = $"{(config["BaseUrl"] ?? "").TrimEnd('/')}/pozvanka/{token}" });
    }

    private static async Task<IResult> RevokeInviteAsync(string token, CalmDbContext db, TimeProvider time, CancellationToken ct) =>
        await db.Invites.Where(i => i.Token == token && i.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.RevokedAt, time.GetUtcNow()), ct) == 1
            ? Results.NoContent()
            : Results.NotFound();
}
