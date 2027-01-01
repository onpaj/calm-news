using CalmNews.Core.Profiles;
using CalmNews.Core.Triage;

namespace CalmNews.Tests.Profiles;

public class CategorySectionsTests
{
    private static IReadOnlyList<CategorySection<(string Category, double Significance)>> Group(
        string[] order, params (string Category, double Significance)[] events) =>
        CategorySections.Group(events, e => e.Category, order);

    [Fact]
    public void Sections_follow_the_readers_order_and_then_the_default_one()
    {
        var sections = Group(["sport", "economy"], ("health", 9), ("economy", 8), ("sport", 7));

        Assert.Equal(["sport", "economy", "health"], sections.Select(s => s.Category));
    }

    [Fact]
    public void A_section_keeps_only_its_most_significant_events()
    {
        var section = Assert.Single(Group([], ("economy", 9), ("economy", 8), ("economy", 7), ("economy", 6)));

        Assert.Equal([9, 8, 7], section.Events.Select(e => e.Significance));
    }

    [Theory]
    [InlineData("")]
    [InlineData("horoskopy")]
    public void Event_without_a_known_category_is_in_the_last_section(string category)
    {
        var sections = Group([], (category, 9), ("sport", 5));

        Assert.Equal(["sport", ""], sections.Select(s => s.Category));
        Assert.Equal((category, 9), Assert.Single(sections[1].Events));
    }

    [Fact]
    public void Categories_without_events_have_no_section() =>
        Assert.Equal("sport", Assert.Single(Group(["economy"], ("sport", 5))).Category);

    [Fact]
    public void Full_order_lists_every_category_exactly_once()
    {
        var order = CategorySections.FullOrder(["sport"]);

        Assert.Equal("sport", order[0]);
        Assert.Equal(TriageCategories.All.Where(c => c != "sport"), order.Skip(1));
    }

    [Fact]
    public void Every_category_has_a_czech_name()
    {
        Assert.All(TriageCategories.All, c => Assert.False(TriageCategories.Label(c) is "" or "Ostatní"));
        Assert.Equal("Domácí politika", TriageCategories.Label("domestic_politics"));
        Assert.Equal("Ostatní", TriageCategories.Label(""));
    }
}
