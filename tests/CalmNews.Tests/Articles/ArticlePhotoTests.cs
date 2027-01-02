using CalmNews.Core.Articles;

namespace CalmNews.Tests.Articles;

public class ArticlePhotoTests
{
    private static ArticlePhoto Photo(string name, int hour, bool isTiny = false) =>
        new($"https://i.cz/{name}.jpg", name, $"https://a.cz/{name}", new DateTimeOffset(2027, 1, 4, hour, 0, 0, TimeSpan.Zero), isTiny);

    [Fact]
    public void Earliest_photo_wins() => Assert.Equal("first", ArticlePhoto.Choose([Photo("second", 9), Photo("first", 8)])!.Source);

    [Fact]
    public void Tiny_photo_gives_way_to_a_later_larger_one() =>
        Assert.Equal("large", ArticlePhoto.Choose([Photo("tiny", 7, isTiny: true), Photo("large", 9)])!.Source);

    [Fact]
    public void Tiny_photo_is_better_than_none() => Assert.Equal("tiny", ArticlePhoto.Choose([Photo("tiny", 7, isTiny: true)])!.Source);

    [Fact]
    public void Photos_of_the_same_time_are_chosen_by_address() =>
        Assert.Equal("a", ArticlePhoto.Choose([Photo("b", 8), Photo("a", 8)])!.Source);

    [Fact]
    public void Same_photo_in_two_articles_of_the_same_time_is_chosen_by_article()
    {
        var a = Photo("a", 8);
        var b = a with { Source = "b", ArticleUrl = "https://b.cz/a" };

        Assert.Equal(a, ArticlePhoto.Choose([b, a]));
        Assert.Equal(a, ArticlePhoto.Choose([a, b]));
    }

    [Fact]
    public void Event_without_photos_has_none() => Assert.Null(ArticlePhoto.Choose([]));
}
