using CalmNews.Infrastructure.Email;

namespace CalmNews.Tests.Email;

public class InviteEmailTests
{
    private const string Link = "https://calm.test/pozvanka/abc";
    private const string About = "calm-news je denní přehled zpráv bez senzací: nejvýš deset událostí, na kterých záleží.";
    private const string Ignore = "Pokud tuhle pozvánku nečekáš, můžeš zprávu ignorovat.";

    private readonly EmailContentParts _content = new InviteEmail("https://calm.test").Render("abc");

    [Fact]
    public void Subject_says_it_is_an_invitation() => Assert.Equal("Pozvánka do calm-news", _content.Subject);

    [Fact]
    public void Both_parts_have_the_link_and_say_what_it_is_for()
    {
        foreach (var part in new[] { _content.Html, _content.Text })
        {
            Assert.Contains(Link, part);
            Assert.Contains(About, part);
            Assert.Contains(Ignore, part);
        }
    }

    [Fact]
    public void Html_has_the_link_under_its_name() =>
        Assert.Matches($"<a href=\"{Link}\"[^>]*>Otevřít pozvánku</a>", _content.Html);
}
