using CalmNews.Infrastructure.Pipeline;
using Hangfire;
using Hangfire.PostgreSql;

namespace CalmNews.Api;

public static class Jobs
{
    private const string Collect = "collect";
    private const string Review = "review";
    private const string Digest = "digest";
    private const string Retention = "retention";
    public static readonly IReadOnlyList<string> Names = [Collect, Review, Digest, Retention];

    public static void AddJobs(this IServiceCollection services, string connectionString)
    {
        services.AddHangfire(config => config.UsePostgreSqlStorage(
            storage => storage.UseNpgsqlConnection(connectionString),
            new PostgreSqlStorageOptions { SchemaName = "hangfire", UseSlidingInvisibilityTimeout = true }));
        // The jobs must not overlap, and the small instance has no room for more at once anyway.
        services.AddHangfireServer(server => server.WorkerCount = 1);
    }

    public static void ScheduleJobs(this IServiceProvider services)
    {
        // A failed run is not repeated: the next scheduled one continues from the states in the database.
        GlobalJobFilters.Filters.Add(new AutomaticRetryAttribute { Attempts = 0 });
        var jobs = services.GetRequiredService<IRecurringJobManager>();
        var prague = new RecurringJobOptions { TimeZone = DigestStep.Prague };
        jobs.AddOrUpdate<PipelineRunner>(Collect, p => p.CollectAsync(CancellationToken.None), "*/15 * * * *", prague);
        jobs.AddOrUpdate<PipelineRunner>(Review, p => p.ReviewAsync(CancellationToken.None), "8,38 * * * *", prague);
        jobs.AddOrUpdate<PipelineRunner>(Digest, p => p.DigestAsync(CancellationToken.None), "*/10 * * * *", prague);
        jobs.AddOrUpdate<PipelineRunner>(Retention, p => p.RetentionAsync(CancellationToken.None), "25 3 * * *", prague);
    }
}
