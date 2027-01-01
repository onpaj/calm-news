using CalmNews.Core.Articles;

namespace CalmNews.Core.Clustering;

public record SampledPair(Article A, Article B, double Similarity);

public static class PairSampler
{
    private const double LowestSimilarity = 0.5;
    private const double BandWidth = 0.1;
    private const int BandCount = 5;

    /// <summary>
    /// Picks pairs evenly across similarity bands. A random sample would be almost only unrelated pairs
    /// and would say nothing about where the threshold belongs. The same input gives the same pairs.
    /// </summary>
    public static IReadOnlyList<SampledPair> Sample(IReadOnlyList<EmbeddedArticle> articles, int count)
    {
        var ranked = Pairs(articles)
            .GroupBy(pair => Math.Min(BandCount - 1, (int)((pair.Similarity - LowestSimilarity) / BandWidth)))
            .SelectMany(band => band
                .OrderBy(pair => StableHash.Of(pair.A.Url + "\n" + pair.B.Url), StringComparer.Ordinal)
                .Select((pair, rank) => (pair, rank, band: band.Key)));

        // Taking by rank goes round the bands, so a sparse band is topped up from the others.
        return [.. ranked.OrderBy(x => x.rank).ThenBy(x => x.band).Take(count).Select(x => x.pair)];
    }

    private static IEnumerable<SampledPair> Pairs(IReadOnlyList<EmbeddedArticle> articles) =>
        from i in Enumerable.Range(0, articles.Count)
        from j in Enumerable.Range(i + 1, articles.Count - i - 1)
        where Similarity.AreWithinWindow(articles[i].Article, articles[j].Article)
        let similarity = Similarity.Cosine(articles[i].Vector, articles[j].Vector)
        where similarity >= LowestSimilarity
        select new SampledPair(articles[i].Article, articles[j].Article, similarity);
}
