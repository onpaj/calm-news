using CalmNews.Infrastructure.Feeds;

namespace CalmNews.Tests.Articles;

public class FeedImageTests
{
    private static string? Image(string xml) => Assert.Single(FeedParser.Parse($"""
        <rss version="2.0" xmlns:media="http://search.yahoo.com/mrss/" xmlns:szn="https://www.seznam.cz"><channel><item>
        <title>Titulek</title><link>https://a.cz/clanek</link><pubDate>Fri, 01 Jan 2027 10:00:00 GMT</pubDate>
        {xml}
        </item></channel></rss>
        """, "A").Articles).ImageUrl;

    [Theory]
    [InlineData("""<enclosure url="https://i.cz/a.jpg" type="image/jpeg"/>""")]
    [InlineData("""<media:content url="https://i.cz/a.jpg"/>""")]
    [InlineData("""<media:group><media:content url="https://i.cz/a.jpg" type="image/jpeg"/></media:group>""")]
    [InlineData("""<media:thumbnail url="https://i.cz/a.jpg" width="240"/>""")]
    [InlineData("""<szn:image><szn:url>https://i.cz/a.jpg</szn:url></szn:image>""")]
    [InlineData("""<szn:image>https://i.cz/a.jpg</szn:image>""")]
    [InlineData("""<description><![CDATA[<img src="https://i.cz/a.jpg"/>Text]]></description>""")]
    public void Reads_every_form_the_feeds_use(string xml) => Assert.Equal("https://i.cz/a.jpg", Image(xml));

    [Fact]
    public void Takes_the_widest_declared_size() => Assert.Equal("https://i.cz/700.jpg", Image("""
        <media:content url="https://i.cz/140.jpg" width="140"/><media:content url="https://i.cz/700.jpg" width="700"/>
        <media:content url="https://i.cz/460.jpg" width="460"/>
        """));

    [Fact]
    public void Takes_the_first_when_no_size_is_declared() => Assert.Equal("https://i.cz/1.jpg", Image(
        """<media:content url="https://i.cz/1.jpg"/><media:content url="https://i.cz/2.jpg"/>"""));

    [Fact]
    public void Skips_a_bad_address_for_a_good_one() => Assert.Equal("https://i.cz/a.jpg", Image(
        """<enclosure url="/a.jpg" type="image/jpeg"/><media:content url="https://i.cz/a.jpg"/>"""));

    [Fact]
    public void Skips_a_tracking_pixel_for_a_photo_of_undeclared_size() => Assert.Equal("https://i.cz/a.jpg", Image("""
        <enclosure url="https://i.cz/a.jpg" type="image/jpeg"/>
        <description><![CDATA[<img src="https://stats.cz/p.gif" width="1" height="1"/>Text]]></description>
        """));

    [Theory]
    [InlineData("""<enclosure url="https://i.cz/a.mp3" type="audio/mpeg"/>""")]
    [InlineData("""<media:content url="https://i.cz/a.mp4" type="video/mp4"/>""")]
    [InlineData("""<media:content url="https://i.cz/a" medium="video"/>""")]
    [InlineData("""<enclosure url="http://i.cz/a.jpg" type="image/jpeg"/>""")]
    [InlineData("""<enclosure url="/a.jpg" type="image/jpeg"/>""")]
    [InlineData("""<enclosure url="data:image/png;base64,AA" type="image/png"/>""")]
    [InlineData("""<enclosure url="javascript:alert(1)" type="image/png"/>""")]
    [InlineData("""<description><![CDATA[<img src="https://stats.cz/p.gif" width="1" height="1"/>Text]]></description>""")]
    [InlineData("")]
    public void Article_without_a_usable_photo_is_kept(string xml) => Assert.Null(Image(xml));

    [Fact]
    public void Refuses_an_address_over_the_limit() =>
        Assert.Null(Image($"""<enclosure url="https://i.cz/{new string('a', 2_000)}" type="image/jpeg"/>"""));
}
