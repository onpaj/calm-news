using CalmNews.Core.Evaluation;

namespace CalmNews.Tests.Evaluation;

public class EvaluationTests
{
    [Theory]
    [InlineData(3.4, SignificanceBand.Low)]
    [InlineData(3.5, SignificanceBand.Medium)]
    [InlineData(6.4, SignificanceBand.Medium)]
    [InlineData(6.5, SignificanceBand.High)]
    public void Maps_significance_to_band(double score, SignificanceBand expected) =>
        Assert.Equal(expected, SignificanceBands.From(score));

    [Fact]
    public void Triage_agreement_counts_missing_scores_as_misses()
    {
        ArticleLabel[] labels =
        [
            new("1", SignificanceBand.High, "economy", false),
            new("2", SignificanceBand.Low, "sport", true),
            new("3", SignificanceBand.Low, "sport", false),
            new("4", SignificanceBand.Low, "sport", false),
        ];
        var scores = new Dictionary<string, Core.Triage.TriageScore>
        {
            ["1"] = TestData.Score(8, "economy"),
            ["2"] = TestData.Score(2, "celebrity_lifestyle", sensationalism: 7),
            ["3"] = TestData.Score(5, "sport"),
        };

        var result = TriageEvaluation.Evaluate(labels, scores);

        Assert.Equal(4, result.Labeled);
        Assert.Equal(1, result.Missing);
        Assert.Equal(0.5, result.BandAgreement);
        Assert.Equal(0.5, result.CategoryAgreement);
        Assert.Equal(0.75, result.SensationalAgreement);
    }

    [Fact]
    public void Nothing_labeled_gives_zero_instead_of_nan() =>
        Assert.Equal(0, TriageEvaluation.Evaluate([], new Dictionary<string, Core.Triage.TriageScore>()).BandAgreement);
}
