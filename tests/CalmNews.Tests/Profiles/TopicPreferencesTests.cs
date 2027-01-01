using CalmNews.Core.Profiles;

namespace CalmNews.Tests.Profiles;

public class TopicPreferencesTests
{
    [Fact]
    public void Level_is_the_average_of_the_keywords_the_reader_has_a_preference_for()
    {
        var levels = new Dictionary<string, int> { ["hokej"] = -2, ["sparta praha"] = -4 };

        Assert.Equal(-3, TopicPreferences.Level(["hokej", "sparta praha", "přestup"], levels));
        Assert.Equal(0, TopicPreferences.Level(["rozpočet"], levels));
        Assert.Equal(0, TopicPreferences.Level([], levels));
    }

    [Theory]
    [InlineData(-6, 5, 0.7)]
    [InlineData(6, 5, 1.3)]
    [InlineData(-1, 6.4, 0.95)]
    [InlineData(-6, 6.5, 1)]
    [InlineData(6, 6.5, 1.3)]
    public void Factor_moves_five_percent_a_level_and_spares_important_events(double level, double significance, double expected) =>
        Assert.Equal(expected, TopicPreferences.Factor(level, significance), 6);

    [Fact]
    public void Rank_lifts_and_lowers_events_but_keeps_important_ones_ahead()
    {
        Assert.True(TopicPreferences.Rank(5.8, 2) > TopicPreferences.Rank(6, 0));      // 6.38 > 6
        Assert.True(TopicPreferences.Rank(6.6, 0) > TopicPreferences.Rank(6.4, 6));    // a minor 8.32 stays behind
        Assert.Equal(7, TopicPreferences.Rank(7, -6), 6);                              // not lowered
        Assert.True(TopicPreferences.Rank(6.6, 6) > TopicPreferences.Rank(7, 0));      // 8.58 > 7
        Assert.True(TopicPreferences.Rank(6.4, 6) > TopicPreferences.Rank(5, 6));      // minor events keep their order
        Assert.True(TopicPreferences.Rank(6.5, -6) > TopicPreferences.Rank(6.49, 6));  // even at the extremes
    }

    [Fact]
    public void An_action_moves_the_six_keywords_carried_by_the_most_articles()
    {
        EventKeyword[] keywords =
        [
            new("h", 2), new("a", 1), new("c", 2), new("e", 2),
            new("i", 3), new("g", 2), new("b", 2), new("f", 2), new("d", 2),
        ];

        Assert.Equal(["i", "b", "c", "d", "e", "f"], TopicPreferences.Topics(keywords));
    }
}
