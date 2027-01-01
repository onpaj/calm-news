using CalmNews.Core.Clustering;

namespace CalmNews.Tests.Clustering;

public class EventAggregateTests
{
    private static EventMember Member(string source, double significance, string hash = "", double weight = 1, double sens = 2, string main = "economy") =>
        new(source, weight, hash.Length > 0 ? hash : source, TestData.Score(significance, main, sens));

    [Fact]
    public void Same_text_in_several_outlets_is_one_source()
    {
        Assert.Equal(1, EventAggregate.CountSources([("iDNES", "x"), ("Lidovky", "x")]));
        Assert.Equal(2, EventAggregate.CountSources([("iDNES", "x"), ("Lidovky", "x"), ("ČT24", "y")]));
        Assert.Equal(2, EventAggregate.CountSources([("A", "x"), ("B", "x"), ("B", "y"), ("A", "z")]));
        Assert.Equal(1, EventAggregate.CountSources([("A", "x"), ("A", "y")]));
    }

    [Fact]
    public void Aggregates_follow_the_plan()
    {
        var result = EventAggregate.Calculate([Member("A", 6, sens: 1), Member("B", 4, weight: 0.5, sens: 9), Member("C", 5, sens: 2)])!;

        Assert.Equal(7.0, result.Significance, 6);
        Assert.Equal(2, result.Sensationalism, 6);
        Assert.Equal(3, result.SourceCount);
        Assert.Equal(0.9, result.Categories["economy"], 6);
    }

    [Fact]
    public void Significance_never_exceeds_the_scale() =>
        Assert.Equal(10, EventAggregate.Calculate([Member("A", 10), Member("B", 9)])!.Significance);

    [Fact]
    public void Event_without_any_score_has_no_aggregate() =>
        Assert.Null(EventAggregate.Calculate([new EventMember("A", 1, "x", null)]));
}
