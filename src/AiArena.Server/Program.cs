using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using AiArena.Orchestration;
using AiArena.Orchestration.Broadcast;
using AiArena.Orchestration.Persistence;
using AiArena.Providers;
using AiArena.Server;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using OpenTelemetry.Metrics;

// Spectator server: broadcasts saved matches live over SignalR, serves the replays, the
// schedule and the leaderboard, and the React app from wwwroot. It also generates matches
// in-process unless Arena:HostOrchestrator is false (then run AiArena.Orchestrator apart,
// on the same database).

// Settings and the web app (wwwroot) are read next to the program; the SQLite file is
// created in the current folder.
var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory });

var settings = builder.Configuration.GetSection(ArenaSettings.Section).Get<ArenaSettings>() ?? new ArenaSettings();
var broadcast = builder.Configuration.GetSection(BroadcastSettings.Section).Get<BroadcastSettings>() ?? new BroadcastSettings();
var hostOrchestrator = builder.Configuration.GetValue("Arena:HostOrchestrator", true);
var pricing = PricingCatalog.CreateDefault();
if (builder.Configuration["Arena:PricingFile"] is { Length: > 0 } pricingFile)
    pricing.LoadOverrides(pricingFile);

builder.Services.AddArena(
    settings,
    builder.Configuration["Database:Provider"] ?? "sqlite",
    builder.Configuration.GetConnectionString("Arena") ?? "Data Source=arena.db",
    pricing,
    hostOrchestrator,
    ArenaVersion.Load(AppContext.BaseDirectory));
builder.Services.AddChannel<SignalRChannelPublisher>(broadcast);
builder.Services.AddBetting(
    builder.Configuration.GetSection(AiArena.Orchestration.Betting.BettingSettings.Section).Get<AiArena.Orchestration.Betting.BettingSettings>() ?? new(),
    builder.Configuration.GetSection(AiArena.Orchestration.Betting.TwitchSettings.Section).Get<AiArena.Orchestration.Betting.TwitchSettings>() ?? new());
builder.Services.AddSingleton(
    builder.Configuration.GetSection(AiArena.Orchestration.Twitch.AlertSettings.Section).Get<AiArena.Orchestration.Twitch.AlertSettings>() ?? new());
// The administrator's alerts (errors, models that stop answering, drifts): Monitoring__DiscordWebhookUrl…
builder.Services.AddSingleton(
    builder.Configuration.GetSection(AiArena.Orchestration.Monitoring.MonitorSettings.Section).Get<AiArena.Orchestration.Monitoring.MonitorSettings>() ?? new());
// Announced live slots: new matches at fixed times (on-demand mode), on the Twitch schedule too.
builder.Services.AddSingleton(
    builder.Configuration.GetSection(AiArena.Orchestration.LiveSlotSettings.Section).Get<AiArena.Orchestration.LiveSlotSettings>() ?? new());
// A small model picks each match's highlights, for the shorts and the clips of reruns.
builder.Services.AddSingleton(
    builder.Configuration.GetSection(AiArena.Orchestration.Highlights.CuratorSettings.Section).Get<AiArena.Orchestration.Highlights.CuratorSettings>() ?? new());
if (hostOrchestrator)
{
    builder.Services.AddHostedService(sp => sp.GetRequiredService<AiArena.Orchestration.Highlights.HighlightCurator>());
    builder.Services.AddHostedService(sp => sp.GetRequiredService<AiArena.Orchestration.LiveSlots>());
    builder.Services.AddHostedService(sp => sp.GetRequiredService<AiArena.Orchestration.Twitch.TwitchSchedule>());
}

// Application Insights, when its connection string is set (Azure sets it on the web app).
if (!string.IsNullOrWhiteSpace(builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]))
{
    builder.Services.AddOpenTelemetry()
        .UseAzureMonitor()
        .WithMetrics(metrics => metrics.AddMeter(ArenaMetrics.MeterName));
}

// The Twitch extension runs on Twitch's domain and reads the public channel and API from there.
// No credentials cross: the admin token is a header that this policy does not allow.
builder.Services.AddCors(options => options.AddPolicy(ExtensionCors.Policy, policy => policy
    .SetIsOriginAllowed(ExtensionCors.IsAllowed)
    .WithHeaders("content-type", "x-requested-with", "x-signalr-user-agent")
    .WithMethods("GET", "POST")));

builder.Services.AddHealthChecks().AddCheck<ArenaHealthCheck>("arena");

// The site is public: each visitor gets a fair share of the API.
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("api", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1) }));
    // A signed-in administrator polls the status every few seconds, from one or several tabs:
    // a wide limit. Without the right token, a low limit slows down token guessing.
    var adminHash = string.IsNullOrWhiteSpace(settings.AdminToken)
        ? null
        : System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(settings.AdminToken));
    options.AddPolicy("admin", context =>
    {
        var address = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        var given = context.Request.Headers["X-Admin-Token"].ToString();
        var signedIn = adminHash is not null && given.Length > 0 && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(given)), adminHash);
        return signedIn
            ? RateLimitPartition.GetFixedWindowLimiter("admin:" + address,
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 600, Window = TimeSpan.FromMinutes(1) })
            : RateLimitPartition.GetFixedWindowLimiter("guess:" + address,
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1) });
    });
});

builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    options.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
});
builder.Services.AddSignalR().AddJsonProtocol(options =>
{
    options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    options.PayloadSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
});

var app = builder.Build();

// The code running, remembered so that reports can tell what each deployment changed.
await app.Services.GetRequiredService<ArenaVersion>().RegisterAsync(
    app.Services.GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<ArenaDbContext>>(),
    app.Services.GetRequiredService<MatchStore>(), DateTime.UtcNow);

if (hostOrchestrator)
{
    RosterValidator.Validate(settings, pricing, app.Services.GetRequiredService<ChatModelFactory>());
    // The broadcaster's Twitch grant, saved by "Connect Twitch" in the administration.
    await app.Services.GetRequiredService<AiArena.Orchestration.Betting.TwitchConnection>().LoadAsync();
    // The video delay of the bets, as last set in the administration.
    await app.Services.GetRequiredService<AiArena.Orchestration.Betting.BettingService>().LoadAsync();
    // Spectators' wishes for coming matches (channel-point rewards).
    await app.Services.GetRequiredService<AiArena.Orchestration.ViewerWishes>().LoadAsync();
    // The stream's volumes the administration saved.
    await app.Services.GetRequiredService<AiArena.Orchestration.StreamSoundService>().LoadAsync();
}

// Behind the App Service front end: rate limits use the visitor's address. Only the last
// X-Forwarded-For entry is used (ForwardLimit 1): the one the front end appended, which a
// visitor cannot forge.
var forwarded = new ForwardedHeadersOptions
{
    ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto,
    ForwardLimit = 1,
};
forwarded.KnownIPNetworks.Clear();
forwarded.KnownProxies.Clear();
app.UseForwardedHeaders(forwarded);
app.UseCors(ExtensionCors.Policy);
app.UseRateLimiter();
app.UseDefaultFiles();
var staticFiles = new StaticFileOptions
{
    // Bundles have hashed names and never change; index.html must always be fresh.
    OnPrepareResponse = context => context.Context.Response.Headers.CacheControl =
        context.File.Name.EndsWith(".html", StringComparison.OrdinalIgnoreCase) ? "no-cache" : "public, max-age=31536000, immutable",
};
app.UseStaticFiles(staticFiles);
app.MapHealthChecks("/health", new HealthCheckOptions
{
    ResponseWriter = (context, report) => context.Response.WriteAsJsonAsync(new
    {
        status = report.Status.ToString(),
        checks = report.Entries.ToDictionary(e => e.Key, e => new { status = e.Value.Status.ToString(), e.Value.Description, e.Value.Data }),
    }),
});
app.MapHub<ChannelHub>("/hubs/channel");
app.MapArenaApi();
if (hostOrchestrator)
    app.MapAdminApi(settings);
// The SPA fallback (/, #/admin…) serves index.html too: same rule, or browsers keep an old page.
app.MapFallbackToFile("index.html", staticFiles);

app.Run();

/// <summary>Spectators only listen: the hub has no method that changes anything.</summary>
public sealed class ChannelHub(ChannelState state) : Hub
{
    public override async Task OnConnectedAsync()
    {
        await Clients.Caller.SendAsync("snapshot", state.Snapshot());
        await base.OnConnectedAsync();
    }

    public ChannelSnapshot GetSnapshot() => state.Snapshot();
}

public sealed class SignalRChannelPublisher(IHubContext<ChannelHub> hub) : IChannelPublisher
{
    public Task MatchStartedAsync(MatchTimeline header, bool isReplay, CancellationToken ct) =>
        hub.Clients.All.SendAsync("matchStarted", header, isReplay, ct);

    public Task ItemsAsync(IReadOnlyList<TimelineItem> items, CancellationToken ct) =>
        hub.Clients.All.SendAsync("items", items, ct);

    public Task MatchEndedAsync(MatchTimeline result, CancellationToken ct) =>
        hub.Clients.All.SendAsync("matchEnded", result, ct);
}

/// <summary>Origins allowed to read the arena from a browser: the Twitch extension, and localhost to test it.</summary>
public static class ExtensionCors
{
    public const string Policy = "twitch-extension";

    public static bool IsAllowed(string origin) =>
        Uri.TryCreate(origin, UriKind.Absolute, out var uri)
        && ((uri.Scheme == Uri.UriSchemeHttps && uri.Host.EndsWith(".ext-twitch.tv", StringComparison.OrdinalIgnoreCase))
            || uri.Host is "localhost" or "127.0.0.1");
}
