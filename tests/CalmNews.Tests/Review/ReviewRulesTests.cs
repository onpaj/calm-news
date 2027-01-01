using CalmNews.Core.Review;

namespace CalmNews.Tests.Review;

public class ReviewRulesTests
{
    private static readonly DateTimeOffset Now = TestData.Day;

    private static ReviewCandidate Event(
        double significance, int sources = 1, int reviews = 0, Verdict? last = null, int sourcesThen = 0, double hoursAgo = 1) =>
        new(significance, sources, reviews, last, sourcesThen, last is null ? null : Now.AddHours(-hoursAgo));

    [Fact]
    public void Reviews_important_or_widely_covered_events()
    {
        Assert.True(ReviewRules.IsDue(Event(6.5), Now));
        Assert.True(ReviewRules.IsDue(Event(5, sources: 4), Now));
        Assert.False(ReviewRules.IsDue(Event(6.4, sources: 3), Now));
        Assert.False(ReviewRules.IsDue(Event(4.9, sources: 9), Now));
    }

    [Fact]
    public void Repeats_when_sources_double_or_a_developing_event_ages()
    {
        Assert.True(ReviewRules.IsDue(Event(7, 4, 1, Verdict.Confirmed, 2), Now));
        Assert.False(ReviewRules.IsDue(Event(7, 3, 1, Verdict.Confirmed, 2), Now));
        Assert.True(ReviewRules.IsDue(Event(7, 2, 1, Verdict.Developing, 2, 6), Now));
        Assert.False(ReviewRules.IsDue(Event(7, 2, 1, Verdict.Developing, 2, 5), Now));
        Assert.False(ReviewRules.IsDue(Event(7, 20, 3, Verdict.Developing, 2, 9), Now));
    }
}
