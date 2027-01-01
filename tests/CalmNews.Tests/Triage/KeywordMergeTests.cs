using CalmNews.Core.Triage;

namespace CalmNews.Tests.Triage;

public class KeywordMergeTests
{
    private static Keyword K(string text, KeywordKind kind = KeywordKind.Topic) => new(text, kind);

    private static string[] Texts(params Keyword[][] articles) => [.. KeywordMerge.Merge(articles).Select(k => k.Text)];

    [Fact]
    public void Keywords_shared_by_more_articles_come_first() =>
        Assert.Equal(["rozpočet", "Praha"], Texts([K("Praha"), K("rozpočet")], [K("rozpočet")]));

    [Fact]
    public void Ties_keep_the_order_of_articles_and_keywords() =>
        Assert.Equal(["b", "a", "c"], Texts([K("b"), K("a")], [K("c")]));

    [Fact]
    public void Keywords_that_differ_in_case_or_spaces_are_one() =>
        Assert.Equal(["Česko"], Texts([K(" Česko ")], [K("česko")]));

    [Fact]
    public void The_most_frequent_spelling_wins_and_the_earliest_on_a_tie()
    {
        Assert.Equal(["DSA"], Texts([K("dsa")], [K("DSA")], [K("DSA")]));
        Assert.Equal(["dsa"], Texts([K("dsa")], [K("DSA")]));
    }

    [Fact]
    public void The_most_frequent_kind_wins() =>
        Assert.Equal([K("DSA", KeywordKind.Org)], KeywordMerge.Merge([[K("DSA")], [K("DSA", KeywordKind.Org)], [K("DSA", KeywordKind.Org)]]));

    [Fact]
    public void A_repeat_within_one_article_counts_once() =>
        Assert.Equal(["y", "x", "EU"], Texts([K("x"), K("EU"), K("eu")], [K("y")], [K("y")]));

    [Fact]
    public void Blank_keywords_are_ignored() =>
        Assert.Equal(["a"], Texts([K(""), K("  "), K("a")]));

    [Fact]
    public void No_articles_give_no_keywords() =>
        Assert.Empty(KeywordMerge.Merge([]));
}
