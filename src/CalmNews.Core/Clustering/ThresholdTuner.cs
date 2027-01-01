namespace CalmNews.Core.Clustering;

public record LabeledPair(double Similarity, bool IsSameEvent);

public record ThresholdQuality(double Threshold, double Precision, double Recall, int Joined);

/// <param name="High">At or above: join without asking. Null if no threshold is precise enough.</param>
/// <param name="Low">Below: a new event without asking. Null if there are no positive pairs.</param>
/// <param name="PairsBetween">Labelled pairs that would be left to the model.</param>
public record TuningResult(
    ThresholdQuality? High, ThresholdQuality? Low, int PairsBetween, IReadOnlyList<ThresholdQuality> Grid);

public static class ThresholdTuner
{
    public const double TargetPrecision = 0.95;
    private const double LowThresholdRecall = 0.98;

    // Precision of a few pairs says nothing: one pair is always 0 % or 100 %.
    private const int MinJoinedPairs = 5;
    private const int FirstPercent = 40;
    private const int LastPercent = 99;

    public static TuningResult Tune(IReadOnlyCollection<LabeledPair> pairs)
    {
        ThresholdQuality[] grid = [.. Enumerable.Range(FirstPercent, LastPercent - FirstPercent + 1)
            .Select(percent => Measure(pairs, percent / 100.0))];

        // Precision can rise and fall, so it has to hold at every higher threshold that still has enough pairs.
        var high = grid
            .Where(q => q.Joined >= MinJoinedPairs)
            .Reverse()
            .TakeWhile(q => q.Precision >= TargetPrecision)
            .LastOrDefault();
        var complete = grid.LastOrDefault(q => q.Recall >= LowThresholdRecall);
        // Well separated pairs would put "low" above "high"; then there is simply no band in between.
        var low = high is not null && complete is not null && complete.Threshold > high.Threshold ? high : complete;
        var between = high is null || low is null
            ? 0
            : pairs.Count(p => p.Similarity >= low.Threshold && p.Similarity < high.Threshold);

        return new TuningResult(high, low, between, grid);
    }

    private static ThresholdQuality Measure(IReadOnlyCollection<LabeledPair> pairs, double threshold)
    {
        var joined = pairs.Count(p => p.Similarity >= threshold);
        var correct = pairs.Count(p => p.Similarity >= threshold && p.IsSameEvent);
        var positives = pairs.Count(p => p.IsSameEvent);
        return new ThresholdQuality(
            threshold,
            joined == 0 ? 0 : (double)correct / joined,
            positives == 0 ? 0 : (double)correct / positives,
            joined);
    }
}
