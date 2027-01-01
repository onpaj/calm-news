using System.Net;
using CalmNews.Infrastructure;
using CalmNews.Infrastructure.Feeds;

namespace CalmNews.Tests.Articles;

public class UntrustedFeedTests
{
    [Theory]
    [InlineData("127.0.0.1", false)]
    [InlineData("10.1.2.3", false)]
    [InlineData("172.31.0.1", false)]
    [InlineData("192.168.1.1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("168.63.129.16", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("255.255.255.255", false)]
    [InlineData("::1", false)]
    [InlineData("::", false)]
    [InlineData("fe80::1", false)]
    [InlineData("fd00::1", false)]
    [InlineData("::ffff:10.0.0.1", false)]
    [InlineData("172.32.0.1", true)]
    [InlineData("93.184.216.34", true)]
    [InlineData("2a00:1450:4014:80e::200e", true)]
    public void Only_public_addresses_are_reachable(string address, bool expected) =>
        Assert.Equal(expected, PublicNetwork.IsPublic(IPAddress.Parse(address)));

    [Fact]
    public async Task Web_client_refuses_a_private_address()
    {
        using var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var http = HttpClients.Web();

        await Assert.ThrowsAsync<HttpRequestException>(() => http.GetAsync($"http://localhost:{port}/", TestContext.Current.CancellationToken));

        Assert.False(listener.Pending());
    }

    [Fact]
    public void Whole_article_in_the_description_is_cut_without_breaking_a_character()
    {
        var text = new string('a', 1_999) + "😀" + new string('b', 50_000);
        var xml = $"<rss><channel><item><title>T</title><link>https://a.cz/1</link><pubDate>Fri, 01 Jan 2027 08:00:00 GMT</pubDate><description>{text}</description></item></channel></rss>";

        var article = Assert.Single(FeedParser.Parse(xml, "A").Articles);

        Assert.Equal(new string('a', 1_999), article.Perex);
    }

    [Fact]
    public void Article_with_an_endless_link_is_skipped()
    {
        var xml = $"<rss><channel><item><title>T</title><link>https://a.cz/{new string('x', 5_000)}</link><pubDate>Fri, 01 Jan 2027 08:00:00 GMT</pubDate></item></channel></rss>";

        Assert.Empty(FeedParser.Parse(xml, "A").Articles);
    }
}
