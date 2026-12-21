using System.Globalization;
using System.Text.Json.Nodes;
using AiArena.Orchestration.Betting;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AiArena.Orchestration.Twitch;

/// <summary>
/// Puts the live slots on the channel's Twitch schedule, so followers see when new matches
/// play: one weekly segment per weekday and slot time, under the slots' title. Segments of a
/// time no longer configured are removed; others on the schedule are left alone. Checked at
/// start and every few hours (right channel:manage:schedule).
/// </summary>
public sealed class TwitchSchedule(TwitchApi api, LiveSlots slots, LiveSlotSettings settings, TimeProvider time, ILogger<TwitchSchedule> logger)
    : BackgroundService
{
    private static readonly TimeSpan Every = TimeSpan.FromHours(6);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Twitch connects at start: give it a moment.
        await Task.Delay(TimeSpan.FromMinutes(1), time, stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            if (slots.Enabled && api.IsConnected && api.Grants(TwitchConnection.ScheduleScope))
            {
                try
                {
                    await SyncAsync(stoppingToken);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogWarning(ex, "Twitch schedule not updated.");
                }
            }
            await Task.Delay(Every, time, stoppingToken);
        }
    }

    /// <summary>Weekday and local time of a start: what makes two weekly segments the same.</summary>
    private (DayOfWeek, TimeSpan) Slot(DateTimeOffset start)
    {
        var local = TimeZoneInfo.ConvertTime(start, slots.Zone);
        return (local.DayOfWeek, local.TimeOfDay);
    }

    public async Task SyncAsync(CancellationToken ct)
    {
        var broadcaster = await api.BroadcasterIdAsync(ct);
        var ours = new List<(string Id, DateTimeOffset Start)>();
        try
        {
            var schedule = await api.SendAsync(HttpMethod.Get, $"/schedule?broadcaster_id={broadcaster}&first=25", null, ct);
            foreach (var segment in schedule["data"]?["segments"]?.AsArray().OfType<JsonObject>() ?? [])
                if (segment["is_recurring"]?.GetValue<bool>() == true && segment["title"]?.GetValue<string>() == slots.Title
                    && DateTimeOffset.TryParse(segment["start_time"]?.GetValue<string>(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var start))
                    ours.Add((segment["id"]!.GetValue<string>(), start));
        }
        catch (TwitchException ex) when (ex.Status == 404)
        {
            // No schedule yet: everything is to create.
        }

        var wanted = slots.Week();
        var have = ours.Select(o => Slot(o.Start)).ToHashSet();
        var keep = wanted.Select(Slot).ToHashSet();
        foreach (var start in wanted.Where(s => !have.Contains(Slot(s))))
        {
            await api.SendAsync(HttpMethod.Post, $"/schedule/segment?broadcaster_id={broadcaster}", new JsonObject
            {
                ["start_time"] = start.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                ["timezone"] = settings.TimeZone,
                ["duration"] = ((int)settings.Duration.TotalMinutes).ToString(CultureInfo.InvariantCulture),
                ["is_recurring"] = true,
                ["title"] = slots.Title,
            }, ct);
            logger.LogInformation("Live slot on the Twitch schedule: {Start}.", start);
        }
        foreach (var (id, start) in ours.Where(o => !keep.Contains(Slot(o.Start))))
        {
            await api.SendAsync(HttpMethod.Delete, $"/schedule/segment?broadcaster_id={broadcaster}&id={Uri.EscapeDataString(id)}", null, ct);
            logger.LogInformation("Old live slot removed from the Twitch schedule: {Start}.", start);
        }
    }
}
