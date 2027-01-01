using System.Net;
using System.Text.Json.Nodes;
using CalmNews.Infrastructure.Llm;

namespace CalmNews.Tests.Llm;

public class EmbeddingClientTests
{
    [Fact]
    public async Task Requests_512_dimensions_and_returns_vectors_in_input_order()
    {
        var http = new StubHttp((HttpStatusCode.OK, """{"data":[{"index":1,"embedding":[0,1]},{"index":0,"embedding":[1,0]}],"usage":{"total_tokens":7}}"""));
        var client = new EmbeddingClient(new HttpClient(http) { BaseAddress = new Uri("https://api.openai.com/") }, "key");

        var batch = await client.EmbedAsync(["a", "b"], TestContext.Current.CancellationToken);

        Assert.Equal([[1f, 0f], [0f, 1f]], batch.Vectors);
        Assert.Equal(7, batch.Tokens);
        Assert.Equal(512, (int)JsonNode.Parse(http.Requests[0].Body)!["dimensions"]!);
    }
}
