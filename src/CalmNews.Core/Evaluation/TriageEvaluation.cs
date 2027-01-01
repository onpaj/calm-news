using CalmNews.Core.Triage;

namespace CalmNews.Core.Evaluation;

public enum SignificanceBand { Low, Medium, High }

public static class SignificanceBands
{
    private const double MediumFrom = 3.5;

    // Same value that triggers a review, so a wrong "high" is exactly a wrong review.
    private const double HighFrom = 6.5;

    public static SignificanceBand From(double significance) => significance switch
    {
        >= HighFrom => SignificanceBand.High,
        >= MediumFrom => SignificanceBand.Medium,
        _ => SignificanceBand.Low,
    };
}

public record ArticleLabel(string Url, SignificanceBand Significance, string Category, bool IsSensational);

public record TriageEvaluationResult(
    int Labeled, int Missing, double BandAgreement, double CategoryAgreement, double SensationalAgreement);

public static class TriageEvaluation
{
    public const double TargetBandAgreement = 0.80;
    public const double TargetCategoryAgreement = 0.90;
    private const double SensationalFrom = 5;

    public static TriageEvaluationResult Evaluate(
        IReadOnlyCollection<ArticleLabel> labels, IReadOnlyDictionary<string, TriageScore> scores)
    {
        return new TriageEvaluationResult(
            labels.Count,
            labels.Count(label => !scores.ContainsKey(label.Url)),
            Share((label, score) => SignificanceBands.From(score.Significance) == label.Significance),
            Share((label, score) => score.MainCategory == label.Category),
            Share((label, score) => score.Sensationalism >= SensationalFrom == label.IsSensational));

        double Share(Func<ArticleLabel, TriageScore, bool> agrees) => labels.Count == 0
            ? 0
            : (double)labels.Count(l => scores.TryGetValue(l.Url, out var score) && agrees(l, score)) / labels.Count;
    }
}
