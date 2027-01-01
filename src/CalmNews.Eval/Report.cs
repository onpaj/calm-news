using System.Globalization;
using System.Text;
using CalmNews.Core.Clustering;
using CalmNews.Core.Evaluation;
using CalmNews.Core.Llm;

namespace CalmNews.Eval;

/// <summary>Markdown for the three measurements. Production volumes are the assumptions of chapter 9 of the plan.</summary>
public static class Report
{
    private const int ArticlesPerDay = 1_200;
    private const int ReviewsPerDay = 25;
    private const int DaysPerMonth = 30;
    private const int ThresholdStep = 5;

    public static string Triage(IReadOnlyCollection<ArticleLabel> labels, IReadOnlyList<TriageRun> runs)
    {
        var text = new StringBuilder($"""
            ## Triage

            Labelled articles: {labels.Count}. Target: significance band ≥ {Percent(TriageEvaluation.TargetBandAgreement)}, main category ≥ {Percent(TriageEvaluation.TargetCategoryAgreement)}.

            | Run | Significance band | Category | Sensational | No score | Failed in total | Tokens per article (in / out) | Estimate per month |
            |---|---|---|---|---|---|---|---|

            """);
        foreach (var run in runs)
        {
            var result = TriageEvaluation.Evaluate(labels, run.Scores);
            text.AppendLine($"| {Name(run.Name)} | {Percent(result.BandAgreement)} | {Percent(result.CategoryAgreement)} | {Percent(result.SensationalAgreement)} | {result.Missing} | {run.Errors.Count} | {PerItem(run.Usage, run.Scores.Count)} | {Monthly(run.Name, run.Usage, run.Scores.Count, ArticlesPerDay)} |");
        }

        return text.ToString();
    }

    public static string Deduplication(IReadOnlyCollection<LabeledPair> pairs, int withoutVector)
    {
        var result = ThresholdTuner.Tune(pairs);
        var text = new StringBuilder($"""
            ## Deduplication

            Labelled pairs: {pairs.Count} (same event: {pairs.Count(p => p.IsSameEvent)}), without an embedding: {withoutVector}. Target: precision ≥ {Percent(ThresholdTuner.TargetPrecision)} at recall ≥ 85 %.

            - T_high: {Threshold(result.High)}
            - T_low: {Threshold(result.Low)}
            - Pairs between the thresholds, which triage would decide: {result.PairsBetween}

            | Threshold | Precision | Recall |
            |---|---|---|

            """);
        foreach (var (quality, _) in result.Grid.Select((quality, index) => (quality, index)).Where(x => x.index % ThresholdStep == 0))
        {
            text.AppendLine($"| {Number(quality.Threshold)} | {Percent(quality.Precision)} | {Percent(quality.Recall)} |");
        }

        return text.ToString();
    }

    public static string Review(IReadOnlyList<GoldenEvent> events, IReadOnlyList<ReviewRun> runs)
    {
        var labelled = events.Where(e => e.Expected is not null).ToList();
        var text = new StringBuilder($"""
            ## Review

            Events with an expected verdict: {labelled.Count} of {events.Count}. Since prompt version r2 the model also gets the full texts that the sites allow to be downloaded.

            | Run | Verdict agreement | Done | Failed | With a verified link | Dropped links | Searches per review | Tokens per review (in / out) | Estimate per month |
            |---|---|---|---|---|---|---|---|---|

            """);
        foreach (var run in runs)
        {
            var agreed = labelled.Count(e => run.Reviews.TryGetValue(e.EventId, out var review) && review.Verdict == e.Expected);
            var withLink = run.Reviews.Values.Count(review => review.Sources.Count > 0);
            var searches = run.Reviews.Count == 0 ? 0 : (double)run.Usage.Searches / run.Reviews.Count;
            text.AppendLine($"| {Name(run.Name)} | {agreed}/{labelled.Count} | {run.Reviews.Count} | {run.Errors.Count} | {withLink} | {run.Reviews.Values.Sum(r => r.DroppedUrls.Count)} | {Number(searches)} | {PerItem(run.Usage, run.Reviews.Count)} | {Monthly(run.Name, run.Usage, run.Reviews.Count, ReviewsPerDay)} |");
        }

        return text.ToString();
    }

    private static string Name(RunName name) => $"{name.Model}, {name.Effort}, {name.PromptVersion}";

    private static string PerItem(LlmUsage usage, int items) =>
        items == 0 ? "–" : $"{usage.InputTokens / items} / {usage.OutputTokens / items}";

    private static string Monthly(RunName name, LlmUsage usage, int items, int itemsPerDay) =>
        items > 0 && ModelPricing.CostUsd(name.Model, usage) is { } cost
            ? $"{Number((double)cost / items * itemsPerDay * DaysPerMonth)} USD"
            : "–";

    private static string Threshold(ThresholdQuality? quality) => quality is null
        ? "not found"
        : $"**{Number(quality.Threshold)}** (precision {Percent(quality.Precision)}, recall {Percent(quality.Recall)})";

    private static string Percent(double share) => $"{Math.Round(share * 100)} %";

    private static string Number(double value) => value.ToString("0.00", CultureInfo.InvariantCulture);
}
