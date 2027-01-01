using System.Text.Json.Nodes;

namespace CalmNews.Infrastructure.Llm;

public record EmbeddingBatch(IReadOnlyList<float[]> Vectors, long Tokens);

public class EmbeddingClient(HttpClient http, string apiKey)
{
    public const int MaxBatchSize = 100;
    public const string Model = "text-embedding-3-small";
    private const int Dimensions = 512;

    public async Task<EmbeddingBatch> EmbedAsync(IReadOnlyList<string> texts, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["model"] = Model,
            ["dimensions"] = Dimensions,
            ["input"] = new JsonArray([.. texts.Select(text => (JsonNode)text)]),
        };
        var reply = await ApiHttp.PostAsync(http, "v1/embeddings", body, [("Authorization", $"Bearer {apiKey}")], ct);

        float[][] vectors = [.. reply["data"]!.AsArray()
            .OrderBy(item => (int)item!["index"]!)
            .Select(item => item!["embedding"]!.AsArray().Select(value => (float)value!).ToArray())];
        if (vectors.Length != texts.Count)
        {
            throw new HttpRequestException($"The embedding API returned {vectors.Length} vectors instead of {texts.Count}.");
        }

        return new EmbeddingBatch(vectors, (long?)reply["usage"]?["total_tokens"] ?? 0);
    }
}
