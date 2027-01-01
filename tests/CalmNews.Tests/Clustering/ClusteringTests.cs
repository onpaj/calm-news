using CalmNews.Core.Clustering;

namespace CalmNews.Tests.Clustering;

public class ClusteringTests
{
    private static EmbeddedArticle Item(string url, float[] vector, double hours = 0) =>
        new(TestData.Article(url, publishedAt: TestData.Day.AddHours(hours)), vector);

    [Fact]
    public void Cosine_ignores_vector_length() =>
        Assert.Equal(1.0, Similarity.Cosine([1, 1], [3, 3]), 6);

    [Fact]
    public void Joins_similar_articles_and_separates_different_ones()
    {
        var clusters = Clusterer.Cluster([Item("a", [1, 0]), Item("b", [0, 1], 1), Item("c", [0.99f, 0.05f], 2)], 0.82);

        Assert.Equal([["a", "c"], ["b"]], clusters.Select(c => c.Select(a => a.Url)));
    }

    [Fact]
    public void Does_not_join_across_more_than_72_hours()
    {
        var clusters = Clusterer.Cluster([Item("a", [1, 0]), Item("b", [1, 0], 73)], 0.82);

        Assert.Equal(2, clusters.Count);
    }

    [Fact]
    public void Significance_is_weighted_maximum_plus_capped_source_bonus()
    {
        Assert.Equal(6.0, EventSignificance.Calculate([(6, 1.0, "A"), (4, 1.0, "A")]), 6);
        Assert.Equal(5.5, EventSignificance.Calculate([(6, 0.5, "A"), (5, 1.0, "B")]), 6);
        Assert.Equal(6.5, EventSignificance.Calculate([.. "ABCDEFGH".Select(s => (5.0, 1.0, s.ToString()))]), 6);
    }

    [Fact]
    public void Tuner_finds_lowest_precise_and_highest_complete_threshold()
    {
        LabeledPair[] pairs = [.. Enumerable.Repeat<LabeledPair[]>(
            [new(0.90, true), new(0.85, true), new(0.80, false), new(0.75, true), new(0.60, false)], 5).SelectMany(p => p)];

        var result = ThresholdTuner.Tune(pairs);

        Assert.Equal(0.81, result.High!.Threshold, 6);
        Assert.Equal(1.0, result.High.Precision, 6);
        Assert.Equal(2 / 3.0, result.High.Recall, 6);
        Assert.Equal(0.75, result.Low!.Threshold, 6);
        Assert.Equal(10, result.PairsBetween);
    }

    [Fact]
    public void Tuner_rejects_threshold_that_stops_being_precise_higher_up()
    {
        LabeledPair[] pairs =
        [
            .. Enumerable.Repeat(new LabeledPair(0.52, true), 100),
            .. Enumerable.Repeat(new LabeledPair(0.90, false), 3),
            .. Enumerable.Repeat(new LabeledPair(0.95, true), 5),
        ];

        Assert.Equal(0.91, ThresholdTuner.Tune(pairs).High!.Threshold, 6);
    }

    [Fact]
    public void Tuner_does_not_trust_a_handful_of_pairs() =>
        Assert.Null(ThresholdTuner.Tune([new(0.9, true), new(0.8, false)]).High);

    [Fact]
    public void Tuner_reports_no_threshold_without_positive_pairs() =>
        Assert.Null(ThresholdTuner.Tune([new(0.9, false)]).High);

    [Fact]
    public void Pair_sampler_spreads_pairs_over_similarity_bands()
    {
        // Angles give a smooth spread of similarities from 1.0 downwards.
        var items = Enumerable.Range(0, 60)
            .Select(i => Item($"u{i}", [MathF.Cos(i * 0.02f), MathF.Sin(i * 0.02f)]))
            .ToList();

        var pairs = PairSampler.Sample(items, 30);

        Assert.Equal(30, pairs.Count);
        Assert.Equal(30, pairs.Distinct().Count());
        Assert.Contains(pairs, p => p.Similarity < 0.65);
        Assert.Contains(pairs, p => p.Similarity > 0.85);
        Assert.Equal(pairs, PairSampler.Sample(items, 30));
    }
}
