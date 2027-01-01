using System.Security.Cryptography;
using System.Text;
using CalmNews.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace CalmNews.Api;

/// <summary>A reader is recognised by the random profile id, from a cookie or from a bearer token (MCP clients).</summary>
public static class Access
{
    private const string CookieName = "calm_profile";
    private const string Bearer = "Bearer ";
    private static readonly TimeSpan CookieLifetime = TimeSpan.FromDays(365);
    private static readonly object ItemKey = new();

    public static void SignIn(HttpContext http, Guid profileId) => http.Response.Cookies.Append(CookieName, profileId.ToString(), new CookieOptions
    {
        HttpOnly = true,
        Secure = http.Request.IsHttps,
        SameSite = SameSiteMode.Lax,
        MaxAge = CookieLifetime,
        IsEssential = true,
    });

    /// <summary>A form on another site could otherwise sign the reader in to somebody else's profile. Browsers always send this
    /// header and a page cannot change it; other clients do not send it.</summary>
    public static bool IsFromAnotherSite(HttpRequest request) =>
        !HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method)
        && request.Headers["Sec-Fetch-Site"].ToString() is "cross-site" or "same-site";

    public static Profile CurrentProfile(this HttpContext http) =>
        (Profile)(http.Items[ItemKey] ?? throw new InvalidOperationException("Endpoint does not require a profile."));

    public static async ValueTask<object?> RequireProfile(EndpointFilterInvocationContext context, EndpointFilterDelegate next) =>
        await FindProfileAsync(context.HttpContext) ? await next(context) : Results.Unauthorized();

    public static async Task<bool> FindProfileAsync(HttpContext http)
    {
        var header = http.Request.Headers.Authorization.ToString();
        var key = header.StartsWith(Bearer, StringComparison.OrdinalIgnoreCase) ? header[Bearer.Length..] : http.Request.Cookies[CookieName];
        if (!Guid.TryParse(key, out var id)) return false;

        var profile = await http.RequestServices.GetRequiredService<CalmDbContext>().Profiles.SingleOrDefaultAsync(p => p.Id == id, http.RequestAborted);
        http.Items[ItemKey] = profile;
        return profile is not null;
    }

    public static async ValueTask<object?> RequireAdmin(EndpointFilterInvocationContext context, EndpointFilterDelegate next) =>
        HasKey(context.HttpContext, "Admin:Key", "X-Admin-Key") ? await next(context) : Results.Unauthorized();

    public static async ValueTask<object?> RequireWorker(EndpointFilterInvocationContext context, EndpointFilterDelegate next) =>
        IsWorker(context.HttpContext) ? await next(context) : Results.Unauthorized();

    public static bool IsWorker(HttpContext http) => HasKey(http, "Worker:Key", "X-Worker-Key");

    private static bool HasKey(HttpContext http, string setting, string header)
    {
        var expected = http.RequestServices.GetRequiredService<IConfiguration>()[setting];
        var given = http.Request.Headers[header].ToString();
        // Without a configured key nobody gets in. Constant time, so the key cannot be guessed by measuring.
        return !string.IsNullOrEmpty(expected)
            && CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(expected)), SHA256.HashData(Encoding.UTF8.GetBytes(given)));
    }
}
