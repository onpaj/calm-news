using CalmNews.Core;
using CalmNews.Core.Profiles;

namespace CalmNews.Tests.Profiles;

public class ThresholdsTests
{
    private static EventFacts Event(double significance = 6, double sensationalism = 2, double negativity = 2, string main = "economy") =>
        new(significance, sensationalism, negativity, TestData.Score(5, main).Categories);

    [Fact]
    public void Filters_by_significance_and_sensationalism()
    {
        var thresholds = new Thresholds { MinSignificance = 5, MaxSensationalism = 7 };

        Assert.True(thresholds.Accepts(Event()));
        Assert.False(thresholds.Accepts(Event(significance: 4.9)));
        Assert.False(thresholds.Accepts(Event(sensationalism: 7.1)));
    }

    [Fact]
    public void Category_can_be_switched_off_or_made_less_important()
    {
        var thresholds = new Thresholds { MinSignificance = 5, Categories = new() { ["sport"] = 0, ["economy"] = 0.5 } };

        Assert.False(thresholds.Accepts(Event(9, main: "sport")));
        Assert.False(thresholds.Accepts(Event(9, main: "economy")));
        Assert.True(thresholds.Accepts(Event(10, main: "economy")));
        Assert.True(thresholds.Accepts(Event(5, main: "health")));
    }

    [Fact]
    public void Important_bad_news_is_never_hidden_for_being_negative()
    {
        var thresholds = new Thresholds { MinSignificance = 3, MaxNegativity = 5 };

        Assert.False(thresholds.Accepts(Event(5, negativity: 8)));
        Assert.True(thresholds.Accepts(Event(6.5, negativity: 8)));
    }

    [Theory]
    [InlineData(-1, 7)]
    [InlineData(5, 11)]
    public void Rejects_values_outside_the_scale(double min, double max) =>
        Assert.NotEmpty(new Thresholds { MinSignificance = min, MaxSensationalism = max }.Validate());

    [Fact]
    public void Rejects_unknown_category() =>
        Assert.NotEmpty(new Thresholds { Categories = new() { ["horoskopy"] = 1 } }.Validate());

    [Fact]
    public void Rejects_unknown_category_in_the_order() =>
        Assert.Equal(["Neznámá kategorie horoskopy."], new Thresholds { CategoryOrder = ["horoskopy"] }.Validate());

    [Fact]
    public void Rejects_category_listed_twice_in_the_order() =>
        Assert.Equal(["Kategorie sport je v pořadí víckrát."], new Thresholds { CategoryOrder = ["sport", "sport", "sport"] }.Validate());

    [Fact]
    public void Accepts_a_partial_order() =>
        Assert.Empty(new Thresholds { CategoryOrder = ["sport", "economy"] }.Validate());

    [Fact]
    public void Settings_saved_before_the_order_existed_have_the_default_order()
    {
        var saved = CoreJson.Parse<Thresholds>("""{"min_significance":4,"categories":{}}""");

        Assert.Equal(4, saved.MinSignificance);
        Assert.Empty(saved.CategoryOrder);
    }
}
