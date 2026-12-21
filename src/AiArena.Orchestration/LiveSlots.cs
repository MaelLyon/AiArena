using System.Globalization;
using AiArena.Orchestration.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AiArena.Orchestration;

public sealed class LiveSlotSettings
{
    public const string Section = "LiveSlots";

    /// <summary>Start times, "HH:mm", each day, in <see cref="TimeZone"/>. Empty: no live slot.</summary>
    public List<string> Times { get; set; } = [];

    /// <summary>IANA time zone of the times (Europe/Paris...).</summary>
    public string TimeZone { get; set; } = "Europe/Paris";

    /// <summary>New matches played in each slot.</summary>
    public int Matches { get; set; } = 3;

    /// <summary>Matches are requested this long before the start: the first one airs about on time.</summary>
    public TimeSpan Lead { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>How long a slot shows on the channel's Twitch schedule.</summary>
    public TimeSpan Duration { get; set; } = TimeSpan.FromMinutes(90);

    /// <summary>The slot's name; empty: a built-in one in the channel's language.</summary>
    public string? Title { get; set; }

    public bool Enabled => Times.Any(t => TryTime(t, out _));

    public static bool TryTime(string text, out TimeSpan time) =>
        TimeSpan.TryParseExact(text.Trim(), @"hh\:mm", CultureInfo.InvariantCulture, out time) && time < TimeSpan.FromDays(1);
}

/// <summary>The next live slot, for the site and the stream.</summary>
/// <param name="TimeZone">Where its time is read, so the stream shows it right whatever its own clock.</param>
public sealed record LiveSlotInfo(DateTimeOffset Start, DateTimeOffset End, int Matches, string Title, string TimeZone, bool OnNow);

/// <summary>
/// Announced live slots, in on-demand mode: at fixed times each day the arena plays new
/// matches, so the channel has a rendezvous instead of reruns only. Requests the slot's
/// matches a few minutes before it starts (the orchestrator plays them, the channel airs them
/// while they are played), again each minute while the queue is full. Remembers the last
/// slot it served across restarts. The budget limits still apply.
/// </summary>
public sealed class LiveSlots(
    LiveSlotSettings settings,
    ArenaSettings arena,
    TimeProvider time,
    ILogger<LiveSlots> logger,
    ArenaOrchestrator? orchestrator = null,
    IDbContextFactory<ArenaDbContext>? contexts = null,
    MatchStore? store = null) : BackgroundService
{
    private const string LastKey = "live-slot-last";

    public TimeZoneInfo Zone { get; } = FindZone(settings.TimeZone);

    public bool Enabled => settings.Enabled && arena.IsOnDemand;

    public string Title => !string.IsNullOrWhiteSpace(settings.Title) ? settings.Title.Trim()
        : arena.EffectiveLanguages[0].StartsWith("fr", StringComparison.OrdinalIgnoreCase)
            ? "Soirée des IA : parties neuves en direct"
            : "AI night: new games live";

    /// <summary>The slot on now, or the next one.</summary>
    public LiveSlotInfo? Next() => Enabled && NextStart(time.GetUtcNow() - settings.Duration) is { } start
        ? new LiveSlotInfo(start, start + settings.Duration, settings.Matches, Title, settings.TimeZone, start <= time.GetUtcNow())
        : null;

    /// <summary>The first slot start after <paramref name="after"/>.</summary>
    public DateTimeOffset? NextStart(DateTimeOffset after)
    {
        var times = settings.Times.Select(t => SettingsTime(t)).OfType<TimeSpan>().Order().ToList();
        if (times.Count == 0)
            return null;
        var local = TimeZoneInfo.ConvertTime(after, Zone);
        for (var day = 0; day <= 1; day++)
            foreach (var at in times)
            {
                var date = local.Date.AddDays(day) + at;
                var start = new DateTimeOffset(date, Zone.GetUtcOffset(date));
                if (start > after)
                    return start;
            }
        return null;
    }

    /// <summary>Every slot start of the coming week, by weekday and time: for the Twitch schedule.</summary>
    public IReadOnlyList<DateTimeOffset> Week()
    {
        var starts = new List<DateTimeOffset>();
        var at = time.GetUtcNow();
        for (var next = NextStart(at); next is { } start && start < at.AddDays(7); next = NextStart(start))
            starts.Add(start);
        return starts;
    }

    private static TimeSpan? SettingsTime(string text) => LiveSlotSettings.TryTime(text, out var at) ? at : null;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!Enabled || orchestrator is null)
            return;
        var last = await LastServedAsync(stoppingToken);
        logger.LogInformation("Live slots at {Times} ({Zone}), {Matches} new match(es) each.",
            string.Join(", ", settings.Times), settings.TimeZone, settings.Matches);
        while (!stoppingToken.IsCancellationRequested)
        {
            // A slot whose requests have not begun yet, even if a restart made it late: until its end.
            var start = NextStart(time.GetUtcNow() - settings.Duration + settings.Lead);
            if (start is null)
                return;
            if (last is { } served && start <= served)
            {
                start = NextStart(served);
                if (start is null)
                    return;
            }
            var wait = start.Value - settings.Lead - time.GetUtcNow();
            if (wait > TimeSpan.Zero)
                await Task.Delay(wait, time, stoppingToken);
            await ServeAsync(start.Value, stoppingToken);
            last = start;
            await SaveLastAsync(start.Value, stoppingToken);
        }
    }

    /// <summary>Requests the slot's matches, again each minute while the queue is full, until the slot ends.</summary>
    public async Task<int> ServeAsync(DateTimeOffset start, CancellationToken ct)
    {
        var requested = 0;
        logger.LogInformation("Live slot of {Start}: {Matches} new match(es).", start, settings.Matches);
        while (requested < settings.Matches && time.GetUtcNow() < start + settings.Duration)
        {
            var result = await orchestrator!.RequestMatchAsync(ct);
            if (result.Accepted)
            {
                requested++;
                continue;
            }
            logger.LogInformation("Live slot waits: {Reason}", result.Message);
            await Task.Delay(TimeSpan.FromMinutes(1), time, ct);
        }
        return requested;
    }

    private async Task<DateTimeOffset?> LastServedAsync(CancellationToken ct)
    {
        if (contexts is null || store is null)
            return null;
        await store.EnsureCreatedAsync(ct);
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == LastKey, ct) is { } saved
            && DateTimeOffset.TryParse(saved.Value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var last)
                ? last
                : null;
    }

    private async Task SaveLastAsync(DateTimeOffset start, CancellationToken ct)
    {
        if (contexts is null || store is null)
            return;
        await using var db = await contexts.CreateDbContextAsync(ct);
        var saved = await db.Settings.FirstOrDefaultAsync(s => s.Key == LastKey, ct);
        if (saved is null)
            db.Settings.Add(saved = new SettingEntity { Key = LastKey });
        saved.Value = start.ToString("O", CultureInfo.InvariantCulture);
        saved.UpdatedAt = time.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
    }

    private static TimeZoneInfo FindZone(string id)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.Utc;
        }
    }
}
