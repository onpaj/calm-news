using CalmNews.Core.Articles;

namespace CalmNews.Tests.Articles;

public class UrlCanonicalizerTests
{
    [Theory]
    [InlineData("https://WWW.Example.cz/Clanek", "https://www.example.cz/Clanek")]
    [InlineData("https://example.cz/a#utm_source=rss&utm_medium=feed", "https://example.cz/a")]
    [InlineData("https://example.cz/a?utm_source=rss&id=7&fbclid=x", "https://example.cz/a?id=7")]
    [InlineData("https://example.cz/a/?utm_source=rss&dop_ab=1", "https://example.cz/a/")]
    [InlineData("https://bbc.co.uk/news/1?at_medium=RSS&at_campaign=rss", "https://bbc.co.uk/news/1")]
    [InlineData(" https://example.cz/a?m=rss ", "https://example.cz/a?m=rss")]
    public void Removes_tracking_but_keeps_meaningful_parts(string input, string expected) =>
        Assert.Equal(expected, UrlCanonicalizer.Canonicalize(input));

    [Theory]
    [InlineData("")]
    [InlineData("/relative/path")]
    [InlineData("javascript:alert(1)")]
    public void Returns_null_for_anything_but_an_absolute_http_url(string input) =>
        Assert.Null(UrlCanonicalizer.Canonicalize(input));
}
