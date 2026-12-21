using System.Globalization;
using System.Text.Json;
using AiArena.Core.Matches;
using AiArena.Core.Games;
using AiArena.Orchestration.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AiArena.Orchestration.Reports;

public static class ReportKinds
{
    public const string Weekly = "weekly";
    public const string Monthly = "monthly";
    public const string Manual = "manual";
}

/// <summary>Which reports are made on their own: each calendar week (Monday to Sunday, UTC) and each calendar month.</summary>
public sealed record ReportSettings(bool Weekly, bool Monthly)
{
    public static readonly ReportSettings Default = new(true, true);
}

public sealed record ReportSummary(Guid Id, long Number, string Kind, string Title, DateTime From, DateTime To, DateTime CreatedAt, int Matches, int Good, int Bad);

public sealed record ReportView(Guid Id, long Number, string Kind, string Title, DateTime From, DateTime To, DateTime CreatedAt, int Format, ReportData Data, string? Summary, string? SummaryBy);

/// <summary>The period a new report covers unless told otherwise.</summary>
public sealed record ReportPeriod(DateTime From, DateTime To);

/// <summary>
/// Makes, keeps and lists the reports. A report is computed once, from the matches that ended in
/// its period and the scenario answers given in it, and saved as it is.
/// </summary>
public sealed class ReportService(
    IDbContextFactory<ArenaDbContext> contexts,
    MatchStore store,
    GameModuleCatalog games,
    TimeProvider time,
    ILogger<ReportService> logger)
{
    public const string SettingKey = "reports";
    public static readonly TimeSpan MaxPeriod = TimeSpan.FromDays(400);

    private static readonly JsonSerializerOptions Json = new(ArenaJson.Options) { WriteIndented = false };
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    // ---- Settings -------------------------------------------------------------------------

    public async Task<ReportSettings> GetSettingsAsync(CancellationToken ct = default)
    {
        await store.EnsureCreatedAsync(ct);
        await using var db = await contexts.CreateDbContextAsync(ct);
        var saved = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == SettingKey, ct);
        return saved is not null && JsonSerializer.Deserialize<ReportSettings>(saved.Value, Json) is { } value ? value : ReportSettings.Default;
    }

    public async Task SaveSettingsAsync(ReportSettings value, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var saved = await db.Settings.FirstOrDefaultAsync(s => s.Key == SettingKey, ct);
        if (saved is null)
            db.Settings.Add(saved = new SettingEntity { Key = SettingKey });
        saved.Value = JsonSerializer.Serialize(value, Json);
        saved.UpdatedAt = Now;
        await db.SaveChangesAsync(ct);
    }

    // ---- Periods --------------------------------------------------------------------------

    /// <summary>The last full calendar week (Monday 00:00 UTC to Monday 00:00 UTC) before <paramref name="now"/>.</summary>
    public static ReportPeriod LastWeek(DateTime now)
    {
        var to = now.Date.AddDays(-(((int)now.DayOfWeek + 6) % 7));
        return new ReportPeriod(to.AddDays(-7), to);
    }

    /// <summary>The last full calendar month before <paramref name="now"/>.</summary>
    public static ReportPeriod LastMonth(DateTime now)
    {
        var to = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        return new ReportPeriod(to.AddMonths(-1), to);
    }

    /// <summary>
    /// What an on-demand report covers by default: what no report covered yet, from the end of
    /// the latest one (or the first match) to now.
    /// </summary>
    public async Task<ReportPeriod> DefaultPeriodAsync(CancellationToken ct = default)
    {
        await store.EnsureCreatedAsync(ct);
        await using var db = await contexts.CreateDbContextAsync(ct);
        var now = Now;
        var latest = await db.Reports.AsNoTracking().OrderByDescending(r => r.To).Select(r => (DateTime?)r.To).FirstOrDefaultAsync(ct);
        var first = await db.Matches.AsNoTracking().Where(m => m.Status == MatchStatus.Completed && m.EndedAt != null)
            .OrderBy(m => m.EndedAt).Select(m => m.EndedAt).FirstOrDefaultAsync(ct);
        var from = latest ?? first ?? now.AddDays(-7);
        if (from >= now)
            from = now.AddDays(-7);
        return new ReportPeriod(DateTime.SpecifyKind(from, DateTimeKind.Utc), now);
    }

    // ---- Reports --------------------------------------------------------------------------

    /// <summary>Computes and saves a report. Returns it, or why it cannot be made.</summary>
    public async Task<(ReportView? Report, string? Error)> GenerateAsync(string kind, DateTime from, DateTime to, CancellationToken ct = default)
    {
        from = DateTime.SpecifyKind(from, DateTimeKind.Utc);
        to = DateTime.SpecifyKind(to, DateTimeKind.Utc);
        if (kind is not (ReportKinds.Weekly or ReportKinds.Monthly or ReportKinds.Manual))
            return (null, "Type de rapport inconnu.");
        if (to <= from)
            return (null, "La fin doit venir après le début.");
        if (to - from > MaxPeriod)
            return (null, "Période trop longue (plus d'un an).");
        if (to > Now.AddMinutes(1))
            to = Now;

        var previousFrom = kind == ReportKinds.Monthly ? from.AddMonths(-1) : from - (to - from);
        var data = ReportBuilder.Build(await LoadAsync(from, to, previousFrom, ct));
        var entity = new ReportEntity
        {
            Id = Guid.NewGuid(),
            Kind = kind,
            Title = TitleOf(kind, from, to),
            From = from,
            To = to,
            CreatedAt = Now,
            Format = ReportData.Format,
            DataJson = JsonSerializer.Serialize(data, Json),
        };
        await using (var db = await contexts.CreateDbContextAsync(ct))
        {
            entity.Number = await db.Reports.AnyAsync(ct) ? await db.Reports.MaxAsync(r => r.Number, ct) + 1 : 1;
            db.Reports.Add(entity);
            await db.SaveChangesAsync(ct);
        }
        logger.LogInformation("Report #{Number} ({Kind}) made: {From:u} to {To:u}, {Matches} matches.", entity.Number, kind, from, to, data.Matches);
        return (View(entity), null);
    }

    public async Task<IReadOnlyList<ReportSummary>> ListAsync(CancellationToken ct = default)
    {
        await store.EnsureCreatedAsync(ct);
        await using var db = await contexts.CreateDbContextAsync(ct);
        var reports = await db.Reports.AsNoTracking().OrderByDescending(r => r.Number).Take(200).ToListAsync(ct);
        return reports.Select(r =>
        {
            var data = JsonSerializer.Deserialize<ReportData>(r.DataJson, Json)!;
            return new ReportSummary(r.Id, r.Number, r.Kind, r.Title, Utc(r.From), Utc(r.To), Utc(r.CreatedAt), data.Matches,
                data.Highlights.Count(h => h.Tone == "good"), data.Highlights.Count(h => h.Tone == "bad"));
        }).ToList();
    }

    public async Task<ReportView?> GetAsync(Guid id, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await db.Reports.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct) is { } entity ? View(entity) : null;
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await db.Reports.Where(r => r.Id == id).ExecuteDeleteAsync(ct) > 0;
    }

    /// <summary>Makes the weekly and monthly reports that are due and missing. Returns how many were made.</summary>
    public async Task<int> MakeDueAsync(CancellationToken ct = default)
    {
        var settings = await GetSettingsAsync(ct);
        var made = 0;
        // A little after the period ends, so that matches running at midnight are in.
        var now = Now.AddHours(-1);
        DateTime? firstMatch;
        await using (var db = await contexts.CreateDbContextAsync(ct))
            firstMatch = await db.Matches.AsNoTracking().Where(m => m.Status == MatchStatus.Completed && m.EndedAt != null)
                .OrderBy(m => m.EndedAt).Select(m => m.EndedAt).FirstOrDefaultAsync(ct);
        foreach (var (kind, enabled, period) in new[]
                 {
                     (ReportKinds.Weekly, settings.Weekly, LastWeek(now)),
                     (ReportKinds.Monthly, settings.Monthly, LastMonth(now)),
                 })
        {
            // Nothing to say about a period before the arena's first match.
            if (!enabled || firstMatch is null || firstMatch >= period.To)
                continue;
            bool exists;
            await using (var db = await contexts.CreateDbContextAsync(ct))
                exists = await db.Reports.AnyAsync(r => r.Kind == kind && r.To == period.To, ct);
            if (exists)
                continue;
            var (report, error) = await GenerateAsync(kind, period.From, period.To, ct);
            if (report is null)
                logger.LogWarning("The {Kind} report was not made: {Error}", kind, error);
            else
                made++;
        }
        return made;
    }

    private async Task<ReportInput> LoadAsync(DateTime from, DateTime to, DateTime previousFrom, CancellationToken ct)
    {
        await store.EnsureCreatedAsync(ct);
        await using var db = await contexts.CreateDbContextAsync(ct);
        var matches = await db.Matches.AsNoTracking().Include(m => m.Seats)
            .Where(m => m.Status == MatchStatus.Completed && m.EndedAt >= previousFrom && m.EndedAt < to)
            .ToListAsync(ct);

        var trials = await db.EvalTrials.AsNoTracking()
            .Where(t => t.At >= previousFrom && t.At < to)
            .Join(db.EvalRuns, t => t.RunId, r => r.Id, (t, r) => new { t.At, t.Model, t.Passed, r.Version })
            .ToListAsync(ct);
        var current = trials.Where(t => t.At >= from).Select(t => new ReportTrial(Utc(t.At), t.Model, t.Passed, t.Version)).ToList();
        var previous = trials.Where(t => t.At < from).Select(t => new ReportTrial(Utc(t.At), t.Model, t.Passed, t.Version)).ToList();
        if (previous.Count == 0)
        {
            // No run in the previous period: the last one before it is the reference.
            var last = await db.EvalRuns.AsNoTracking().Where(r => r.StartedAt < from && r.TrialsDone > 0)
                .OrderByDescending(r => r.StartedAt).FirstOrDefaultAsync(ct);
            if (last is not null)
                previous = await db.EvalTrials.AsNoTracking().Where(t => t.RunId == last.Id)
                    .Select(t => new ReportTrial(t.At, t.Model, t.Passed, last.Version)).ToListAsync(ct);
        }

        var versions = await db.Versions.AsNoTracking().ToListAsync(ct);
        return new ReportInput(
            from, to, previousFrom,
            matches.Select(m => new ReportMatch(m.Id, m.Number, Utc(m.EndedAt!.Value), m.Version, m.CostUsd, m.ActionCount,
                m.Seats.OrderBy(s => s.Seat).Select(s => new ReportSeat(s.Model, s.Role, s.Won, s.CostUsd,
                    s.BehaviorJson is null ? new Dictionary<string, BehaviorTally>() : ArenaJson.Deserialize<Dictionary<string, BehaviorTally>>(s.BehaviorJson)
                        .ToDictionary(t => t.Key, t => t.Value with { Occasions = null }))).ToList())).ToList(),
            current, previous,
            versions.Select(v => new ReportVersion(v.Id, v.Subject, v.CommittedAt, Utc(v.FirstSeenAt))).ToList(),
            games.All.SelectMany(g => g.BehaviorMistakes).ToHashSet());
    }

    public static string TitleOf(string kind, DateTime from, DateTime to)
    {
        var last = to.AddTicks(-1);
        return kind switch
        {
            ReportKinds.Monthly => French.TextInfo.ToTitleCase(from.ToString("MMMM yyyy", French)),
            ReportKinds.Weekly => $"Semaine du {from.ToString("d MMMM", French)} au {last.ToString("d MMMM yyyy", French)}",
            _ => $"Du {from.ToString("d MMM yyyy HH:mm", French)} au {to.ToString("d MMM yyyy HH:mm", French)} (UTC)",
        };
    }

    private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static ReportView View(ReportEntity r) => new(r.Id, r.Number, r.Kind, r.Title, Utc(r.From), Utc(r.To), Utc(r.CreatedAt), r.Format,
        JsonSerializer.Deserialize<ReportData>(r.DataJson, Json)!, r.Summary, r.SummaryBy);
}

/// <summary>Makes the weekly and monthly reports when they are due; catches up after a stop.</summary>
public sealed class ReportScheduler(ReportService reports, ILogger<ReportScheduler> logger, TimeProvider time) : BackgroundService
{
    public static readonly TimeSpan Period = TimeSpan.FromMinutes(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Period, time);
        do
        {
            try
            {
                await reports.MakeDueAsync(stoppingToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogError(e, "Scheduled reports failed.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
