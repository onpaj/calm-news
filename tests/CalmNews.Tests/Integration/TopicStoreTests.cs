using CalmNews.Infrastructure.Pipeline;
using Microsoft.EntityFrameworkCore;

namespace CalmNews.Tests.Integration;

public sealed class TopicStoreTests(Postgres postgres) : IAsyncDisposable
{
    private readonly TestApp _app = new(postgres);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    /// <summary>Keywords of every event, in alphabetical order.</summary>
    private Task<string[][]> KeywordsAsync(string[]? only = null) => _app.QueryAsync(async db =>
    {
        var ids = await db.Clusters.OrderBy(c => c.NeutralTitle).Select(c => c.Id).ToListAsync(Ct);
        var keywords = await new TopicStore(db).KeywordsAsync(ids, Ct, only);
        return ids.Where(keywords.ContainsKey)
            .Select(id => keywords[id].Select(k => k.Keyword).Order(StringComparer.Ordinal).ToArray()).ToArray();
    });

    [Fact]
    public async Task Keywords_can_be_restricted_to_the_learned_ones()
    {
        _app.World.Publish("ct24", "Derby", 0, keywords: [("hokej", "topic"), ("sparta praha", "org"), ("praha", "place")]);
        _app.World.Publish("novinky", "Rozpočet", 1.5, keywords: [("daně", "topic")]);
        await _app.Pipeline.CollectAsync(Ct);

        Assert.Equal([["hokej", "sparta praha"], ["daně"]], await KeywordsAsync());
        Assert.Equal([["hokej"]], await KeywordsAsync(["hokej", "praha", "tenis"]));
    }
}
