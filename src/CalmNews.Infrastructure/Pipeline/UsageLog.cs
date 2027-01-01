using CalmNews.Core.Llm;
using CalmNews.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CalmNews.Infrastructure.Pipeline;

public static class Stages
{
    public const string Embedding = "embedding";
    public const string Triage = "triage";
    public const string Review = "review";
    public const string LocalTriage = "triage-local";
    public const string LocalReview = "review-local";
}

/// <summary>Daily totals of calls by stage; the daily ceilings are read from here.</summary>
public class UsageLog(CalmDbContext db, TimeProvider time)
{
    private DateOnly Today => DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);

    public Task AddAsync(string stage, string model, LlmUsage usage, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"""
            INSERT INTO llm_usage (day, stage, model, calls, input_tokens, output_tokens, searches)
            VALUES ({Today}, {stage}, {model}, 1, {usage.InputTokens}, {usage.OutputTokens}, {usage.Searches})
            ON CONFLICT (day, stage, model) DO UPDATE SET
                calls = llm_usage.calls + 1,
                input_tokens = llm_usage.input_tokens + excluded.input_tokens,
                output_tokens = llm_usage.output_tokens + excluded.output_tokens,
                searches = llm_usage.searches + excluded.searches
            """, ct);

    public Task<int> CallsTodayAsync(string stage, CancellationToken ct) =>
        db.LlmUsage.Where(u => u.Day == Today && u.Stage == stage).SumAsync(u => u.Calls, ct);
}
