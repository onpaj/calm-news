using CalmNews.Core.Clustering;
using CalmNews.Core.Llm;

namespace CalmNews.Infrastructure.Pipeline;

public class PipelineOptions
{
    public string TriageModel { get; set; } = "claude-haiku-5-5";
    public string TriageEffort { get; set; } = "medium";
    public string ReviewModel { get; set; } = "claude-opus-5-6";
    public string ReviewEffort { get; set; } = "medium";
    public double HighThreshold { get; set; } = ClusteringThresholds.High;
    public double LowThreshold { get; set; } = ClusteringThresholds.Low;

    /// <summary>Ceilings on paid calls per UTC day. A review on Opus costs about 0.34 USD (measured 2027-01-01).</summary>
    public int MaxReviewsPerDay { get; set; } = 10;
    public int MaxTriagesPerDay { get; set; } = 3_000;

    /// <summary>Ceilings on calls made by the local worker, so that it leaves some of the subscription to its owner.</summary>
    public int MaxLocalReviewsPerDay { get; set; } = 30;
    public int MaxLocalTriagesPerDay { get; set; } = 3_000;

    /// <summary>Whether the paid API may do what the local worker cannot.</summary>
    public bool ApiFallback { get; set; } = true;

    /// <summary>Without the fallback, articles waiting longer than this are worth a warning.</summary>
    public int MaxWaitHours { get; set; } = 12;

    /// <summary>Older items in a feed are ignored; some feeds go back months.</summary>
    public int MaxArticleAgeHours { get; set; } = 48;
    public int RetentionDays { get; set; } = 30;

    public ModelSettings Triage => new(TriageModel, TriageEffort);
    public ModelSettings Review => new(ReviewModel, ReviewEffort);
}
