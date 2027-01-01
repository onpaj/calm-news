using System.Numerics.Tensors;
using CalmNews.Core.Articles;

namespace CalmNews.Core.Clustering;

public record EmbeddedArticle(Article Article, float[] Vector);

public static class Similarity
{
    public static readonly TimeSpan Window = TimeSpan.FromHours(72);

    public static double Cosine(float[] a, float[] b) => TensorPrimitives.CosineSimilarity(a, b);

    public static bool AreWithinWindow(Article a, Article b) => (a.PublishedAt - b.PublishedAt).Duration() <= Window;
}

/// <summary>In-memory version of the clustering step: an article joins the cluster of its nearest earlier neighbour.</summary>
public static class Clusterer
{
    public static IReadOnlyList<IReadOnlyList<Article>> Cluster(IEnumerable<EmbeddedArticle> articles, double threshold)
    {
        var placed = new List<(EmbeddedArticle Item, int Cluster)>();
        var clusterCount = 0;
        foreach (var item in articles.OrderBy(a => a.Article.PublishedAt))
        {
            var nearest = placed
                .Where(p => Similarity.AreWithinWindow(p.Item.Article, item.Article))
                .Select(p => (p.Cluster, Score: Similarity.Cosine(p.Item.Vector, item.Vector)))
                .DefaultIfEmpty((Cluster: -1, Score: double.MinValue))
                .MaxBy(p => p.Score);
            placed.Add((item, nearest.Score >= threshold ? nearest.Cluster : clusterCount++));
        }

        return [.. placed
            .GroupBy(p => p.Cluster, p => p.Item.Article)
            .Select(group => (IReadOnlyList<Article>)[.. group])];
    }
}
