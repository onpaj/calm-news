using System.Net;
using CalmNews.Infrastructure.Feeds;

namespace CalmNews.Tests.Articles;

public class FeedClientTests
{
    private static readonly FeedSource Source = new("A", "https://a.cz/rss", "cs", 1);

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, "")]
    [InlineData(HttpStatusCode.OK, "<html><body>odstávka")]
    public async Task Broken_source_is_reported_not_thrown(HttpStatusCode status, string body)
    {
        var result = await new FeedClient(new HttpClient(new StubHttp((status, body))))
            .FetchAsync(Source, TestContext.Current.CancellationToken);

        Assert.Null(result.Feed);
        Assert.NotNull(result.Error);
    }
}
