using CalmNews.Core.Profiles;

namespace CalmNews.Tests.Profiles;

public class TopicPreferencesTests
{
    [Fact]
    public void Level_is_the_highest_wish_for_more_plus_the_lowest_wish_for_less()
    {
        var levels = new Dictionary<string, int> { ["hokej"] = -2, ["sparta praha"] = -4, ["nhl"] = 1, ["olympiáda"] = 3 };

        Assert.Equal(-1, TopicPreferences.Level(["hokej", "sparta praha", "nhl", "olympiáda", "přestup"], levels));
        Assert.Equal(3, TopicPreferences.Level(["nhl", "olympiáda"], levels));
        Assert.Equal(-4, TopicPreferences.Level(["hokej", "sparta praha", "přestup"], levels));
        Assert.Equal(0, TopicPreferences.Level(["rozpočet"], levels));
        Assert.Equal(0, TopicPreferences.Level([], levels));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void An_action_never_moves_the_level_of_an_event_against_the_reader(int step)
    {
        const int Combinations = 20_000;
        string[] keywords = ["a", "b", "c", "d", "e", "f", "g", "h"];
        var random = new Random(1);   // a fixed seed, so that every run checks the same combinations

        for (var i = 0; i < Combinations; i++)
        {
            string[] carried = keywords[..random.Next(1, keywords.Length + 1)];
            var before = carried.Where(_ => random.Next(2) == 0)
                .ToDictionary(k => k, _ => random.Next(-TopicPreferences.MaxLevel, TopicPreferences.MaxLevel + 1));
            string[] moved = carried[..random.Next(1, Math.Min(carried.Length, TopicPreferences.MaxTopicsPerEvent) + 1)];

            var change = TopicPreferences.Level(carried, Move(before, moved, step)) - TopicPreferences.Level(carried, before);

            Assert.True(change * step >= 0, $"{string.Join(", ", before)}; moved {string.Join(", ", moved)} by {step}: level changed by {change}");
        }
    }

    /// <summary>The levels after an action, as they are stored: within the limits and without those that returned to 0.</summary>
    private static Dictionary<string, int> Move(Dictionary<string, int> levels, string[] moved, int step) =>
        levels.Keys.Union(moved)
            .Select(k => (Keyword: k, Level: levels.GetValueOrDefault(k) + (moved.Contains(k) ? step : 0)))
            .Where(x => x.Level != 0)
            .ToDictionary(x => x.Keyword, x => Math.Clamp(x.Level, -TopicPreferences.MaxLevel, TopicPreferences.MaxLevel));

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
        Assert.True(TopicPreferences.Rank(6.4, 6) > TopicPreferences.Rank(5, 6));      // minor events keep their order
        Assert.True(TopicPreferences.Rank(6.5, -6) > TopicPreferences.Rank(6.49, 6));  // even at the extremes
    }

    [Theory]
    [InlineData(-6)]
    [InlineData(0)]
    [InlineData(6)]
    public void Rank_orders_important_events_by_significance_alone(double level)
    {
        Assert.Equal(6.5, TopicPreferences.Rank(6.5, level), 6);
        Assert.Equal(8, TopicPreferences.Rank(8, level), 6);
        Assert.True(TopicPreferences.Rank(8, 0) > TopicPreferences.Rank(6.5, level));
        Assert.True(TopicPreferences.Rank(7, 0) > TopicPreferences.Rank(6.6, level));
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
