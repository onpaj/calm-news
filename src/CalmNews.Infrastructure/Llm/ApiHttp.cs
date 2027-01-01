using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace CalmNews.Infrastructure.Llm;

internal static class ApiHttp
{
    private const int MaxErrorLength = 500;

    public static async Task<JsonNode> PostAsync(
        HttpClient http, string path, JsonNode body, (string Name, string Value)[] headers, CancellationToken ct)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        foreach (var (name, value) in headers) message.Headers.Add(name, value);

        using var response = await http.SendAsync(message, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
        {
            var detail = text.Length > MaxErrorLength ? text[..MaxErrorLength] : text;
            throw new HttpRequestException(
                $"{http.BaseAddress}{path}: HTTP {(int)response.StatusCode}: {detail}", null, response.StatusCode);
        }

        return JsonNode.Parse(text) ?? throw new HttpRequestException($"{path}: prázdná odpověď");
    }
}
