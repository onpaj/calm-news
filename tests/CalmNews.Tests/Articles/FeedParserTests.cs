using CalmNews.Infrastructure.Feeds;

namespace CalmNews.Tests.Articles;

// Hand-written samples that mirror the shapes of the real feeds without copying publishers' texts.
public class FeedParserTests
{
    private static string Rss(string items) =>
        $"""<?xml version="1.0" encoding="utf-8"?><rss version="2.0" xmlns:dc="http://purl.org/dc/elements/1.1/"><channel><title>T</title>{items}</channel></rss>""";

    [Fact]
    public void Reads_rss_item_with_html_description_and_categories()
    {
        var xml = Rss("""
            <item><title>Vláda &amp; rozpočet</title><link>https://a.cz/1?utm_source=rss</link>
            <description><![CDATA[<img src="x.jpg" /><br />První&nbsp;věta. <p>Druhá věta.</p>]]></description>
            <category>Domácí</category><category>Ekonomika</category>
            <pubDate>Fri, 01 Jan 2027 08:01:00 +0100</pubDate></item>
            """);

        var article = Assert.Single(FeedParser.Parse(xml, "A").Articles);

        Assert.Equal("https://a.cz/1", article.Url);
        Assert.Equal("A", article.Source);
        Assert.Equal("Vláda & rozpočet", article.Title);
        Assert.Equal("První věta. Druhá věta.", article.Perex);
        Assert.Equal(["Domácí", "Ekonomika"], article.RssCategories);
        Assert.Equal(new DateTimeOffset(2027, 1, 1, 7, 1, 0, TimeSpan.Zero), article.PublishedAt.ToUniversalTime());
    }

    [Fact]
    public void Reads_gmt_pubdate_and_dublin_core_date()
    {
        var xml = Rss("""
            <item><title>G</title><link>https://a.cz/1</link><pubDate>Thu, 31 Dec 2026 04:12:13 GMT</pubDate></item>
            <item><title>D</title><link>https://a.cz/2</link><dc:date>2026-12-31T22:48:10Z</dc:date></item>
            """);

        var articles = FeedParser.Parse(xml, "A").Articles;

        Assert.Equal(new DateTimeOffset(2026, 12, 31, 4, 12, 13, TimeSpan.Zero), articles[0].PublishedAt);
        Assert.Equal(new DateTimeOffset(2026, 12, 31, 22, 48, 10, TimeSpan.Zero), articles[1].PublishedAt);
    }

    [Fact]
    public void Reads_atom_entry_using_the_alternate_link()
    {
        const string xml = """
            <feed xmlns="http://www.w3.org/2005/Atom"><entry><title type="html">Titulek &lt;b&gt;A&lt;/b&gt;</title>
            <link rel="self" href="https://a.cz/self"/><link rel="alternate" href="https://a.cz/clanek"/>
            <summary>Perex</summary><category term="Svět"/><published>2027-01-01T06:00:00+01:00</published></entry></feed>
            """;

        var article = Assert.Single(FeedParser.Parse(xml, "A").Articles);

        Assert.Equal("https://a.cz/clanek", article.Url);
        Assert.Equal("Titulek A", article.Title);
        Assert.Equal("Perex", article.Perex);
        Assert.Equal(["Svět"], article.RssCategories);
    }

    [Fact]
    public void Counts_items_without_title_link_or_date_as_skipped()
    {
        var xml = Rss("""
            <item><title></title><link>https://a.cz/1</link><pubDate>Thu, 31 Dec 2026 04:12:13 GMT</pubDate></item>
            <item><title>X</title><pubDate>Thu, 31 Dec 2026 04:12:13 GMT</pubDate></item>
            <item><title>X</title><link>https://a.cz/2</link><pubDate>včera</pubDate></item>
            """);

        var result = FeedParser.Parse(xml, "A");

        Assert.Empty(result.Articles);
        Assert.Equal(3, result.Skipped);
    }

    [Fact]
    public void Refuses_dtd_so_entities_cannot_expand() =>
        Assert.ThrowsAny<System.Xml.XmlException>(() =>
            FeedParser.Parse("""<!DOCTYPE rss [<!ENTITY a "b">]><rss><channel/></rss>""", "A"));
}
