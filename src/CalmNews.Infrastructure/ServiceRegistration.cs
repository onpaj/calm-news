using Azure.Communication.Email;
using CalmNews.Core.Llm;
using CalmNews.Infrastructure.Data;
using CalmNews.Infrastructure.Email;
using CalmNews.Infrastructure.Feeds;
using CalmNews.Infrastructure.Llm;
using CalmNews.Infrastructure.Pipeline;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CalmNews.Infrastructure;

public static class ServiceRegistration
{
    public static IServiceCollection AddCalmNews(this IServiceCollection services, IConfiguration config)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.Configure<PipelineOptions>(config.GetSection("Pipeline"));
        services.AddDbContext<CalmDbContext>(options => CalmDbContext.Configure(options, config.GetConnectionString("Default")
            ?? throw new InvalidOperationException("Missing ConnectionStrings:Default.")));

        // Shared for the life of the application, so that connections and DNS records are managed in one place.
        var web = HttpClients.Web();
        services.AddSingleton(new FeedClient(web));
        // Scoped, because it remembers robots.txt and that should not last longer than one job.
        services.AddScoped<IFullTextClient>(_ => new FullTextClient(web));
        services.AddSingleton<ILlmClient>(new ClaudeClient(HttpClients.Anthropic(), config["Anthropic:ApiKey"] ?? ""));
        services.AddSingleton(provider => new WorkerHub(
            provider.GetRequiredService<TimeProvider>(), isEnabled: config["Worker:Key"] is { Length: > 0 }));
        services.AddSingleton(new EmbeddingClient(HttpClients.OpenAi(), config["OpenAI:ApiKey"] ?? ""));
        services.AddSingleton<IEmailSender>(config["Email:ConnectionString"] is { Length: > 0 } connection && config["Email:From"] is { Length: > 0 } from
            ? new AzureEmailSender(new EmailClient(connection), from)
            : new MissingEmailSender());
        var baseUrl = (config["BaseUrl"] ?? "").TrimEnd('/');
        services.AddSingleton(new DigestEmail(baseUrl)).AddSingleton(new InviteEmail(baseUrl));

        services.AddScoped<UsageLog>().AddScoped<LlmRouter>().AddScoped<ClusterStore>().AddScoped<EventQuery>()
            .AddScoped<TopicStore>().AddScoped<WorkerStatsQuery>();
        services.AddScoped<IngestStep>().AddScoped<EmbedStep>().AddScoped<ClusterStep>().AddScoped<TriageStep>()
            .AddScoped<MergeStep>().AddScoped<ReviewStep>().AddScoped<DigestStep>().AddScoped<RetentionStep>();
        return services.AddSingleton<PipelineRunner>();
    }
}
