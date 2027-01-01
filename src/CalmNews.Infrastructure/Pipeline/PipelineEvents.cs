using Microsoft.Extensions.Logging;

namespace CalmNews.Infrastructure.Pipeline;

/// <summary>Log events that alerts in infra/ look for. Renaming one means changing the alert as well.</summary>
public static class PipelineEvents
{
    public static readonly EventId SourceFailing = new(1001, nameof(SourceFailing));
    public static readonly EventId NoNewArticles = new(1002, nameof(NoNewArticles));
    public static readonly EventId BudgetNearlySpent = new(1003, nameof(BudgetNearlySpent));
    public static readonly EventId StepFailed = new(1004, nameof(StepFailed));
    public static readonly EventId WorkerMissing = new(1005, nameof(WorkerMissing));
}
