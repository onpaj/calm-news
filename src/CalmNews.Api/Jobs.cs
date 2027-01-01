using CalmNews.Infrastructure.Pipeline;
using Hangfire;
using Hangfire.PostgreSql;

namespace CalmNews.Api;

public static class Jobs
{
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
        jobs.AddOrUpdate<PipelineRunner>("collect", p => p.CollectAsync(CancellationToken.None), "*/15 * * * *", prague);
        jobs.AddOrUpdate<PipelineRunner>("review", p => p.ReviewAsync(CancellationToken.None), "8,38 * * * *", prague);
        jobs.AddOrUpdate<PipelineRunner>("digest", p => p.DigestAsync(CancellationToken.None), "*/10 * * * *", prague);
        jobs.AddOrUpdate<PipelineRunner>("retention", p => p.RetentionAsync(CancellationToken.None), "25 3 * * *", prague);
    }
}
