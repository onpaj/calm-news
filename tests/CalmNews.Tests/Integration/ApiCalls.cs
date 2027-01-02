using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using CalmNews.Infrastructure.Data;

namespace CalmNews.Tests.Integration;

/// <summary>What the tests of the API do as a reader.</summary>
internal static class ApiCalls
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<(HttpClient Client, string Key)> ReaderAsync(TestApp app)
    {
        await app.ChangeAsync(db =>
        {
            if (!db.Invites.Any()) db.Invites.Add(new Invite { Token = "pozvanka", CreatedAt = app.World.Now });
        });
        var client = app.CreateClient();
        var response = await client.PostAsync("/api/invites/pozvanka/accept", null, Ct);
        response.EnsureSuccessStatusCode();
        return (client, (string)(await response.Content.ReadFromJsonAsync<JsonNode>(Ct))!["accessKey"]!);
    }

    public static HttpClient KeyAdmin(TestApp app)
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Admin-Key", TestApp.AdminKey);
        return client;
    }

    /// <summary>A reader who was made admin, holding the profile cookie and no admin key.</summary>
    public static async Task<(HttpClient Client, string Key)> CookieAdminAsync(TestApp app)
    {
        var (client, key) = await ReaderAsync(app);
        (await SetAdminAsync(KeyAdmin(app), key, isAdmin: true)).EnsureSuccessStatusCode();
        return (client, key);
    }

    public static Task<HttpResponseMessage> SetAdminAsync(HttpClient client, string accessKey, bool isAdmin) =>
        client.PutAsJsonAsync("/api/admin/admins", new { accessKey, isAdmin }, Ct);

    public static Task<JsonNode?> GetAsync(HttpClient client, string url) => client.GetFromJsonAsync<JsonNode>(url, Ct);

    public static Task<HttpResponseMessage> PreferAsync(HttpClient client, long id, string direction) =>
        client.PostAsJsonAsync($"/api/events/{id}/preference", new { direction }, Ct);

    /// <summary>Sends the action and returns the topics of the answer.</summary>
    public static async Task<(string Keyword, int Level)[]> MovedAsync(HttpClient client, long id, string direction)
    {
        var response = await PreferAsync(client, id, direction);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return Topics(await response.Content.ReadFromJsonAsync<JsonNode>(Ct));
    }

    public static (string Keyword, int Level)[] Topics(JsonNode? answer) =>
        [.. answer!.AsArray().Select(t => ((string)t!["keyword"]!, (int)t["level"]!))];

    public static async Task<long> EventAsync(HttpClient client, string title) => (long)(await GetAsync(client, "/api/events"))!.AsArray()
        .Single(e => (string?)e!["title"] == $"Věcně: {title}")!["id"]!;

    /// <summary>Titles of the listed events as they were published, in the order of the list.</summary>
    public static async Task<string[]> TitlesAsync(HttpClient client, string url = "/api/events") =>
        [.. (await GetAsync(client, url))!.AsArray().Select(e => ((string)e!["title"]!).Replace("Věcně: ", ""))];
}
