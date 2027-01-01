using System.Net;
using CalmNews.Core.Profiles;
using CalmNews.Infrastructure.Data;
using CalmNews.Infrastructure.Email;

namespace CalmNews.Tests.Email;

public class DigestEmailTests
{
    [Fact]
    public void Every_section_has_a_heading_and_events_without_a_category_are_under_ostatni()
    {
        var sections = new[]
        {
            new CategorySection<Cluster>("health", [new Cluster { Id = 1, NeutralTitle = "Očkování" }]),
            new CategorySection<Cluster>("", [new Cluster { Id = 2, NeutralTitle = "Nezařazená" }]),
        };

        var content = new DigestEmail("https://calm.test").Render(new DateOnly(2027, 1, 4), sections);

        Assert.Contains("\n\nZDRAVÍ\n\nOčkování\n", content.Text);
        Assert.Contains("\n\nOSTATNÍ\n\nNezařazená\n", content.Text);
        Assert.Contains($">{WebUtility.HtmlEncode("Zdraví")}</h2>", content.Html);
        Assert.Contains($">{WebUtility.HtmlEncode("Ostatní")}</h2>", content.Html);
    }
}
