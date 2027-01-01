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
            ## Triáž

            Označených článků: {labels.Count}. Cíl: pásmo významnosti ≥ {Percent(TriageEvaluation.TargetBandAgreement)}, hlavní kategorie ≥ {Percent(TriageEvaluation.TargetCategoryAgreement)}.

            | Běh | Pásmo významnosti | Kategorie | Senzace | Bez skóre | Selhalo celkem | Tokeny na článek (vstup / výstup) | Odhad za měsíc |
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
            ## Deduplikace

            Označených párů: {pairs.Count} (stejná událost: {pairs.Count(p => p.IsSameEvent)}), bez embeddingu: {withoutVector}. Cíl: přesnost ≥ {Percent(ThresholdTuner.TargetPrecision)} při úplnosti ≥ 85 %.

            - T_high: {Threshold(result.High)}
            - T_low: {Threshold(result.Low)}
            - Páry mezi prahy, o kterých by rozhodovala triáž: {result.PairsBetween}

            | Práh | Přesnost | Úplnost |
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
            ## Revize

            Událostí s očekávaným verdiktem: {labelled.Count} z {events.Count}. Model nedostává plné texty (ty přijdou ve fázi 2), vstup proto bude v provozu větší.

            | Běh | Shoda verdiktu | Hotovo | Selhalo | S ověřeným odkazem | Zahozené odkazy | Hledání na revizi | Tokeny na revizi (vstup / výstup) | Odhad za měsíc |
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
        ? "nenalezen"
        : $"**{Number(quality.Threshold)}** (přesnost {Percent(quality.Precision)}, úplnost {Percent(quality.Recall)})";

    private static string Percent(double share) => $"{Math.Round(share * 100)} %";

    private static string Number(double value) => value.ToString("0.00", CultureInfo.InvariantCulture);
}
