using System.Net;
using CalmNews.Infrastructure.Feeds;

namespace CalmNews.Tests.Articles;

public class FullTextTests
{
    private const string Agent = "calm-news";

    [Theory]
    [InlineData("User-agent: *\nDisallow: /", "/a", false)]
    [InlineData("User-agent: *\nDisallow:", "/a", true)]
    [InlineData("User-agent: *\nDisallow: /a\nAllow: /a/b", "/a/b/c", true)]
    [InlineData("User-agent: *\nDisallow: /*.pdf$", "/x/y.pdf", false)]
    [InlineData("User-agent: *\nDisallow: /*.pdf$", "/x/y.pdf?a", true)]
    [InlineData("User-agent: GPTBot\nDisallow: /\n\nUser-agent: *\nAllow: /", "/a", true)]
    [InlineData("User-agent: *\nAllow: /\n\nUser-agent: Calm-News\nDisallow: /", "/a", false)]
    [InlineData("User-agent: GPTBot\nUser-agent: *\nDisallow: /a # komentář", "/a", false)]
    [InlineData("<html>nic</html>", "/a", true)]
    public void Robots_rules(string robots, string path, bool allowed) =>
        Assert.Equal(allowed, RobotsTxt.Parse(robots, Agent).IsAllowed(path));

    private static string Page(string body) => $"<html><body><nav><p>{new string('m', 300)}</p></nav>{body}</body></html>";

    [Fact]
    public async Task Reads_article_paragraphs_without_navigation_or_scripts()
    {
        var text = new string('a', 250);
        var http = new StubHttp((HttpStatusCode.NotFound, ""), (HttpStatusCode.OK, Page($"<article><p>{text}</p><script>x()</script><p>Druhý.</p></article>")));

        var result = await new FullTextClient(new HttpClient(http)).FetchAsync("https://a.cz/1", TestContext.Current.CancellationToken);

        Assert.Equal(text + "\nDruhý.", result);
    }

    [Fact]
    public async Task Does_not_download_what_robots_forbid()
    {
        var http = new StubHttp((HttpStatusCode.OK, "User-agent: *\nDisallow: /"));

        Assert.Null(await new FullTextClient(new HttpClient(http)).FetchAsync("https://a.cz/1", TestContext.Current.CancellationToken));
        Assert.Single(http.Requests);
    }

    [Fact]
    public async Task Unreachable_robots_means_no_download()
    {
        var http = new StubHttp((HttpStatusCode.InternalServerError, ""));

        Assert.Null(await new FullTextClient(new HttpClient(http)).FetchAsync("https://a.cz/1", TestContext.Current.CancellationToken));
    }
}
