using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using CalmNews.Api;
using CalmNews.Api.Endpoints;
using CalmNews.Infrastructure;
using CalmNews.Infrastructure.Data;
using Microsoft.AspNetCore.HttpOverrides;
using OpenTelemetry.Instrumentation.AspNetCore;

const int RequestsPerMinute = 120;
string[] KeyPaths = ["/api/profile/open", "/api/invites", "/api/admin/invites", "/pozvanka", "/feed.xml"];

var builder = WebApplication.CreateBuilder(args);
var connection = builder.Configuration.GetConnectionString("Default") ?? throw new InvalidOperationException("Missing ConnectionStrings:Default.");

builder.Services.AddCalmNews(builder.Configuration);
builder.Services.AddHttpContextAccessor();
builder.Services.ConfigureHttpJsonOptions(json => json.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower)));
builder.Services.AddMcpServer().WithHttpTransport(http => http.Stateless = true).WithTools<McpTools>();
builder.Services.AddHealthChecks().AddAsyncCheck("database", async ct =>
{
    await using var database = new Npgsql.NpgsqlConnection(connection);
    await database.OpenAsync(ct);
    return Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckResult.Healthy();
});
if (!string.IsNullOrEmpty(builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]))
{
    builder.Services.AddOpenTelemetry().UseAzureMonitor();
    // These addresses contain keys, which do not belong in logs.
    builder.Services.Configure<AspNetCoreTraceInstrumentationOptions>(tracing =>
        tracing.Filter = http => !KeyPaths.Any(path => http.Request.Path.StartsWithSegments(path)));
}

// Access keys travel in URLs and headers, so guessing them has to be slow.
builder.Services.AddRateLimiter(limiter =>
{
    limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    limiter.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
        // The worker calls more often than a reader may. Only the right key lifts the limit, so guessing stays slow.
        http.Request.Path.StartsWithSegments("/api/worker") && Access.IsWorker(http)
            ? RateLimitPartition.GetNoLimiter("worker")
            : RateLimitPartition.GetFixedWindowLimiter(
                http.Connection.RemoteIpAddress?.ToString() ?? "",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = RequestsPerMinute, Window = TimeSpan.FromMinutes(1) }));
});
builder.Services.Configure<ForwardedHeadersOptions>(forwarded =>
{
    // App Service is the only way in and its proxy has no fixed address. Only the last entry, added by it, is trusted.
    forwarded.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    forwarded.KnownIPNetworks.Clear();
    forwarded.KnownProxies.Clear();
});

var hasJobs = builder.Configuration.GetValue("Jobs:Enabled", true);
if (hasJobs) builder.Services.AddJobs(connection);

var app = builder.Build();
await using (var scope = app.Services.CreateAsyncScope())
{
    await DatabaseSetup.PrepareAsync(
        scope.ServiceProvider.GetRequiredService<CalmDbContext>(), Path.Combine(AppContext.BaseDirectory, "sources.json"), app.Lifetime.ApplicationStopping);
}

if (hasJobs) app.Services.ScheduleJobs();

app.UseForwardedHeaders();
if (!app.Environment.IsDevelopment()) app.UseHsts();
app.Use((http, next) =>
{
    var headers = http.Response.Headers;
    // Photos load from the publishers, whose image hosts are many and change.
    headers.ContentSecurityPolicy = "default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: https:; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
    headers.XContentTypeOptions = "nosniff";
    // Article links must not tell publishers an address that contains an access key.
    headers["Referrer-Policy"] = "no-referrer";
    return next(http);
});
app.UseStaticFiles();
app.UseRateLimiter();

app.Use((http, next) =>
{
    if (!Access.IsFromAnotherSite(http.Request)) return next(http);
    http.Response.StatusCode = StatusCodes.Status403Forbidden;
    return Task.CompletedTask;
});

app.MapHealthChecks("/health");
// Lets the deployment tell the new version from the old one that is still answering.
app.MapGet("/version", (IConfiguration config) => config["AppVersion"] ?? "local");
app.MapEvents();
app.MapProfiles();
app.MapAdmin();
app.MapWorker();
app.UseWhen(http => http.Request.Path.StartsWithSegments("/mcp"), mcp => mcp.Use(async (http, next) =>
{
    if (await Access.FindProfileAsync(http)) await next(http);
    else http.Response.StatusCode = StatusCodes.Status401Unauthorized;
}));
app.MapMcp("/mcp");
app.Map("/api/{**rest}", () => Results.NotFound());
app.MapFallbackToFile("index.html");

await app.RunAsync();

public partial class Program;
