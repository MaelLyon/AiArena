using System.Text;
using System.Text.Json.Nodes;
using AiArena.Orchestration.Betting;
using AiArena.Orchestration.Broadcast;
using Microsoft.Extensions.Logging;

namespace AiArena.Orchestration.Twitch;

public sealed class AlertSettings
{
    public const string Section = "Alerts";

    /// <summary>A Discord channel's webhook (Channel settings, Integrations, Webhooks). Empty: no alert.</summary>
    public string? DiscordWebhookUrl { get; set; }

    /// <summary>
    /// At most one alert in this time: a run of new matches (an evening's session) makes one
    /// alert, not one per match.
    /// </summary>
    public TimeSpan MinGap { get; set; } = TimeSpan.FromMinutes(45);

    /// <summary>Where to watch, in the alert: https://twitch.tv/LOGIN of the connected account when not set.</summary>
    public string? WatchUrl { get; set; }
}

/// <summary>
/// Tells a Discord channel when a new match (not a rerun) goes on air, so the regulars come
/// back at the right time. Never holds the channel up; a failure is only logged.
/// </summary>
public sealed class DiscordAlerts(
    HttpClient http, AlertSettings settings, TwitchApi twitch, ArenaSettings arena, TimeProvider time, ILogger<DiscordAlerts> logger) : IChannelObserver
{
    private DateTimeOffset _last = DateTimeOffset.MinValue;

    public Task OnAirAsync(MatchOnAir match, CancellationToken ct)
    {
        if (match.IsReplay || string.IsNullOrWhiteSpace(settings.DiscordWebhookUrl))
            return Task.CompletedTask;
        var now = time.GetUtcNow();
        if (now - _last < settings.MinGap)
            return Task.CompletedTask;
        _last = now;
        _ = SendAsync(match, ct);
        return Task.CompletedTask;
    }

    public Task OffAirAsync(MatchOnAir match, string? outcome, CancellationToken ct) => Task.CompletedTask;

    /// <summary>Sends the alert; returns once Discord answered (tests wait on it).</summary>
    public async Task SendAsync(MatchOnAir match, CancellationToken ct)
    {
        try
        {
            var fr = arena.EffectiveLanguages[0].StartsWith("fr", StringComparison.OrdinalIgnoreCase);
            var url = await WatchUrlAsync(ct);
            var models = string.Join(", ", StreamTitle.Models(match.Models ?? [], fr));
            var text = fr
                ? $"🔴 **Partie neuve en direct** : partie #{match.Number}{(models.Length > 0 ? $", {models}" : "")}. Venez parier vos points !"
                : $"🔴 **New game live**: game #{match.Number}{(models.Length > 0 ? $", {models}" : "")}. Come and bet your points!";
            var body = new JsonObject
            {
                ["content"] = url is null ? text : $"{text}\n{url}",
                // Only the link, no ping of @everyone or a role.
                ["allowed_mentions"] = new JsonObject { ["parse"] = new JsonArray() },
            };
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            using var response = await http.PostAsync(settings.DiscordWebhookUrl,
                new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), timeout.Token);
            if (!response.IsSuccessStatusCode)
                logger.LogWarning("Discord refused the alert: {Status}.", (int)response.StatusCode);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Discord alert not sent.");
        }
    }

    private async Task<string?> WatchUrlAsync(CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(settings.WatchUrl))
            return settings.WatchUrl;
        if (!twitch.IsConnected)
            return null;
        try
        {
            return await twitch.BroadcasterLoginAsync(ct) is { } login ? $"https://twitch.tv/{login}" : null;
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }
}
