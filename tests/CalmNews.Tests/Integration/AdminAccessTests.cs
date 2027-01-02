using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using static CalmNews.Tests.Integration.ApiCalls;

namespace CalmNews.Tests.Integration;

public sealed class AdminAccessTests(Postgres postgres) : IAsyncDisposable
{
    private const string StatusUrl = "/api/admin/status";

    private readonly TestApp _app = new(postgres);

    /// <summary>Every admin route open to an admin profile, as HTTP method and address.</summary>
    public static TheoryData<string, string> Routes => new()
    {
        { "GET", StatusUrl },
        { "POST", "/api/admin/jobs/collect" },
        { "GET", "/api/admin/invites" },
        { "POST", "/api/admin/invites" },
        { "POST", "/api/admin/invites/x/send" },
        { "DELETE", "/api/admin/invites/x" },
        { "GET", "/api/admin/profiles" },
        { "DELETE", "/api/admin/profiles/x" },
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    private static async Task<HttpStatusCode> SendAsync(HttpClient client, string method, string url)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), url);
        // Without a body the invitation would be refused before access is checked.
        if (request.Method == HttpMethod.Post) request.Content = JsonContent.Create(new { note = "test" });
        using var response = await client.SendAsync(request, Ct);
        return response.StatusCode;
    }

    private static HttpClient WithBearer(HttpClient client, string key)
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return client;
    }

    private Task<bool> IsAdminAsync(string key) =>
        _app.QueryAsync(db => db.Profiles.Where(p => p.Id == Guid.Parse(key)).Select(p => p.IsAdmin).SingleAsync(Ct));

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Admin_cookie_and_admin_key_get_in(string method, string url)
    {
        var (cookieAdmin, _) = await CookieAdminAsync(_app);

        Assert.NotEqual(HttpStatusCode.Unauthorized, await SendAsync(cookieAdmin, method, url));
        Assert.NotEqual(HttpStatusCode.Unauthorized, await SendAsync(KeyAdmin(_app), method, url));
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Reader_cookie_bearer_token_and_nobody_stay_out(string method, string url)
    {
        var (_, adminKey) = await CookieAdminAsync(_app);
        var (reader, _) = await ReaderAsync(_app);
        var (readerWithAdminToken, _) = await ReaderAsync(_app);
        HttpClient[] outsiders =
        [
            reader,
            WithBearer(_app.CreateClient(), adminKey),
            WithBearer(readerWithAdminToken, adminKey),
            _app.CreateClient(),
        ];

        foreach (var outsider in outsiders)
            Assert.Equal(HttpStatusCode.Unauthorized, await SendAsync(outsider, method, url));
    }

    [Fact]
    public async Task Flag_is_set_with_the_key_only()
    {
        var (admin, _) = await CookieAdminAsync(_app);
        var (_, readerKey) = await ReaderAsync(_app);

        Assert.Equal(HttpStatusCode.Unauthorized, (await SetAdminAsync(admin, readerKey, isAdmin: true)).StatusCode);
        Assert.False(await IsAdminAsync(readerKey));

        Assert.Equal(HttpStatusCode.NoContent, (await SetAdminAsync(KeyAdmin(_app), readerKey, isAdmin: true)).StatusCode);
        Assert.True(await IsAdminAsync(readerKey));
    }

    [Fact]
    public async Task Flag_cannot_be_set_with_an_access_key_as_token_or_without_credentials()
    {
        var (_, adminKey) = await CookieAdminAsync(_app);
        var (_, readerKey) = await ReaderAsync(_app);

        foreach (var outsider in new[] { WithBearer(_app.CreateClient(), adminKey), _app.CreateClient() })
            Assert.Equal(HttpStatusCode.Unauthorized, (await SetAdminAsync(outsider, readerKey, isAdmin: true)).StatusCode);

        Assert.False(await IsAdminAsync(readerKey));
    }

    [Fact]
    public async Task Request_without_the_flag_is_refused_and_changes_nothing()
    {
        var (_, key) = await CookieAdminAsync(_app);

        var response = await KeyAdmin(_app).PutAsJsonAsync("/api/admin/admins", new { accessKey = key }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(await IsAdminAsync(key));
    }

    [Fact]
    public async Task Cleared_flag_closes_the_admin_endpoints_again()
    {
        var (admin, key) = await CookieAdminAsync(_app);

        Assert.Equal(HttpStatusCode.NoContent, (await SetAdminAsync(KeyAdmin(_app), key, isAdmin: false)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await admin.GetAsync(StatusUrl, Ct)).StatusCode);
    }

    [Fact]
    public async Task Unknown_access_key_is_not_found()
    {
        var response = await SetAdminAsync(KeyAdmin(_app), Guid.NewGuid().ToString(), isAdmin: true);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Profile_says_whether_it_is_admin_and_cannot_make_itself_one()
    {
        var (client, key) = await ReaderAsync(_app);
        async Task<bool> SaysAdminAsync() => (bool)(await GetAsync(client, "/api/profile"))!["isAdmin"]!;
        Assert.False(await SaysAdminAsync());

        var update = new { name = "Já", digestHour = 7, thresholds = new { minSignificance = 5 }, isAdmin = true };
        (await client.PutAsJsonAsync("/api/profile", update, Ct)).EnsureSuccessStatusCode();
        Assert.False(await SaysAdminAsync());
        Assert.False(await IsAdminAsync(key));

        (await SetAdminAsync(KeyAdmin(_app), key, isAdmin: true)).EnsureSuccessStatusCode();
        Assert.True(await SaysAdminAsync());
    }
}
