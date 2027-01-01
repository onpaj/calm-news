using CalmNews.Core.Articles;

namespace CalmNews.Tests.Articles;

public class ArticleMergeTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Keeps_first_version_of_known_url_and_adds_new_ones_in_time_order()
    {
        var existing = new[] { TestData.Article("https://a.cz/1", title: "Původní", publishedAt: Now.AddHours(-2)) };
        var fetched = new[]
        {
            TestData.Article("https://a.cz/1", title: "Změněný", publishedAt: Now.AddHours(-2)),
            TestData.Article("https://a.cz/2", publishedAt: Now.AddHours(-3)),
        };

        var merged = ArticleMerge.Merge(existing, fetched, notBefore: Now.AddHours(-24));

        Assert.Equal(["https://a.cz/2", "https://a.cz/1"], merged.Select(a => a.Url));
        Assert.Equal("Původní", merged[1].Title);
    }

    [Fact]
    public void Drops_fetched_articles_older_than_the_window_but_never_existing_ones()
    {
        var old = Now.AddHours(-30);

        var merged = ArticleMerge.Merge(
            [TestData.Article("https://a.cz/kept", publishedAt: old)],
            [TestData.Article("https://a.cz/dropped", publishedAt: old)],
            notBefore: Now.AddHours(-24));

        Assert.Equal("https://a.cz/kept", Assert.Single(merged).Url);
    }
}
