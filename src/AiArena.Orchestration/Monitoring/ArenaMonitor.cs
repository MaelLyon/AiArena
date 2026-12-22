using System.Globalization;
using System.Text.Json.Nodes;
using AiArena.Core.Matches;
using AiArena.Orchestration.Persistence;
using AiArena.Orchestration.Reports;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AiArena.Orchestration.Monitoring;

/// <summary>Thresholds of the alerts. Section "Monitoring" (Monitoring__DiscordWebhookUrl…).</summary>
public sealed class MonitorSettings
{
    public const string Section = "Monitoring";

    public bool Enabled { get; set; } = true;

    /// <summary>
    /// A Discord webhook for the administrator's alerts. Not the public one of the matches
    /// (Alerts:DiscordWebhookUrl): spectators do not need to read them. Empty: alerts stay in the administration.
    /// </summary>
    public string? DiscordWebhookUrl { get; set; }

    /// <summary>The site's address, for a link to the administration in Discord (https://…).</summary>
    public string? SiteUrl { get; set; }

    /// <summary>The recent period watched.</summary>
    public TimeSpan Window { get; set; } = TimeSpan.FromHours(24);

    /// <summary>The period before it, the usual level a model is compared with.</summary>
    public TimeSpan Baseline { get; set; } = TimeSpan.FromDays(14);

    /// <summary>How often the checks run.</summary>
    public TimeSpan Every { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>A finding still true within this time of the last one is the same alert: no new message.</summary>
    public TimeSpan Repeat { get; set; } = TimeSpan.FromHours(24);

    /// <summary>A rate must rise by at least this much (0.05 = 5 points), besides being significant.</summary>
    public double MinRise { get; set; } = 0.05;

    /// <summary>An average (latency, tokens) must grow by at least this factor, besides being significant.</summary>
    public double MinRatio { get; set; } = 1.5;

    /// <summary>Rejected answers in this share of a model's decisions is alarming even without a usual level.</summary>
    public double HighInvalid { get; set; } = 0.25;

    /// <summary>Fallback moves in this share of a model's decisions is alarming even without a usual level.</summary>
    public double HighFallback { get; set; } = 0.10;

    /// <summary>A model whose calls fail (provider, timeout) in this share of its decisions no longer answers well.</summary>
    public double SilentShare { get; set; } = 0.30;

    /// <summary>Decisions needed to say a model no longer answers.</summary>
    public int SilentDecisions { get; set; } = 20;

    /// <summary>Stopped or failed matches in the window that make an alert.</summary>
    public int FailedMatches { get; set; } = 2;

    /// <summary>A model's pass rate on the scenarios must drop by this much, at the same code version.</summary>
    public double ScenarioDrop { get; set; } = 0.10;
}

public static class AlertRules
{
    public const string Errors = "errors";
    public const string Fallbacks = "fallbacks";
    public const string Silent = "silent";
    public const string Latency = "latency";
    public const string Tokens = "tokens";
    public const string FailedMatches = "failed_matches";
    public const string ScenarioDrift = "scenario_drift";
}

/// <summary>Something wrong found by a check.</summary>
/// <param name="Link">A page of the site that shows it (#/…), if any.</param>
public sealed record AlertFinding(string Rule, string? Model, AlertSeverity Severity, string Title, string Detail, string? Link = null)
{
    /// <summary>The same rule on the same model is the same alert while it lasts.</summary>
    public string Key => Model is null ? Rule : $"{Rule}|{Model}";
}

/// <param name="Active">Still found by the latest check.</param>
public sealed record AlertView(
    Guid Id, string Rule, string? Model, AlertSeverity Severity, string Title, string Detail, string? Link,
    DateTime CreatedAt, DateTime LastSeenAt, int Seen, DateTime? AcknowledgedAt, bool Active);

public sealed record AlertsView(IReadOnlyList<AlertView> Alerts, int Unread, DateTime? LastCheck, bool Discord);

/// <summary>
/// Watches the arena from the database, without any model call: rejected answers, fallback
/// moves, models that stop answering, latency, tokens, stopped matches, and scenario results that
/// drop while the code did not change (the provider changed the model). Each finding is kept in
/// the administration; a new one is also sent to the administrator's Discord, if set. A finding
/// still true at the next checks stays the same alert, so a lasting problem makes one message.
/// </summary>
public sealed class ArenaMonitor(
    IDbContextFactory<ArenaDbContext> contexts, MonitorSettings settings, HttpClient http, TimeProvider time, ILogger<ArenaMonitor> logger)
{
    private DateTime? _lastCheck;

    private sealed record ModelWindow(Dictionary<string, BehaviorTally> Tallies, List<double> Latencies, List<double> Tokens);

    /// <summary>What is wrong now, by every rule.</summary>
    public async Task<IReadOnlyList<AlertFinding>> FindAsync(CancellationToken ct = default)
    {
        // The administration is in French: decimal commas in the texts. The culture set here stays in this call.
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
        var now = time.GetUtcNow().UtcDateTime;
        var since = now - settings.Window;
        var start = since - settings.Baseline;
        await using var db = await contexts.CreateDbContextAsync(ct);
        var seats = await (
                from m in db.Matches.AsNoTracking()
                where m.Status == MatchStatus.Completed && m.EndedAt >= start && m.EndedAt <= now
                join s in db.Set<SeatEntity>().AsNoTracking() on m.Id equals s.MatchId
                where s.Model != MatchStore.SimulatedModel && s.BehaviorJson != null
                select new { m.EndedAt, s.Model, s.BehaviorJson })
            .ToListAsync(ct);

        ModelWindow Pool(IEnumerable<string> jsons)
        {
            var pooled = new Dictionary<string, BehaviorTally>();
            var latencies = new List<double>();
            var tokens = new List<double>();
            foreach (var json in jsons)
            {
                var tallies = ArenaJson.Deserialize<Dictionary<string, BehaviorTally>>(json);
                foreach (var (key, tally) in tallies)
                    pooled[key] = pooled.TryGetValue(key, out var sum)
                        ? sum with { Value = sum.Value + tally.Value, Opportunities = sum.Opportunities + tally.Opportunities, Occasions = null }
                        : tally with { Occasions = null };
                if (tallies.GetValueOrDefault(DecisionMetrics.LatencyMs) is { Opportunities: > 0 } latency)
                    latencies.Add(latency.Value / latency.Opportunities);
                if (tallies.GetValueOrDefault(DecisionMetrics.InputTokens) is { Opportunities: > 0 } input)
                    tokens.Add(input.Value / input.Opportunities);
            }
            return new ModelWindow(pooled, latencies, tokens);
        }

        var findings = new List<AlertFinding>();
        foreach (var model in seats.Select(s => s.Model).Distinct().Order(StringComparer.Ordinal))
        {
            var recent = Pool(seats.Where(s => s.Model == model && s.EndedAt >= since).Select(s => s.BehaviorJson!));
            if (recent.Tallies.Count == 0)
                continue;
            var usual = Pool(seats.Where(s => s.Model == model && s.EndedAt < since).Select(s => s.BehaviorJson!));
            findings.AddRange(ModelFindings(model, recent, usual));
        }
        findings.AddRange(await FailedMatchesAsync(db, since, now, ct));
        findings.AddRange(await ScenarioDriftAsync(db, since, ct));
        return findings;
    }

    private IEnumerable<AlertFinding> ModelFindings(string model, ModelWindow recent, ModelWindow usual)
    {
        var days = Math.Max(1, (int)Math.Ceiling(settings.Window.TotalDays));
        string Cases(string key) => $"#/behavior/{key}?model={Uri.EscapeDataString(model)}&days={days}";
        BehaviorTally Get(ModelWindow w, string key) => w.Tallies.GetValueOrDefault(key) ?? new BehaviorTally(0, 0);

        // A model that no longer answers: its calls fail at the provider or never come back.
        var decisions = Get(recent, DecisionMetrics.InvalidReply).Opportunities;
        var failing = Get(recent, DecisionErrors.Provider).Value + Get(recent, DecisionErrors.Timeout).Value;
        if (decisions >= settings.SilentDecisions && failing / decisions >= settings.SilentShare)
            yield return new AlertFinding(AlertRules.Silent, model, AlertSeverity.Critical,
                $"{model} répond mal : appels en échec dans {Percent(failing / decisions)} des décisions",
                $"{failing:0} décisions sur {decisions} ont eu une erreur du fournisseur ou un délai dépassé ({Window()}). " +
                "Vérifier le quota, la clé ou l'état du fournisseur ; retirer le modèle du roster si cela dure.",
                Cases(DecisionErrors.Provider));

        foreach (var (rule, key, high, what) in new[]
                 {
                     (AlertRules.Errors, DecisionMetrics.InvalidReply, settings.HighInvalid, "réponses invalides"),
                     (AlertRules.Fallbacks, DecisionMetrics.Fallback, settings.HighFallback, "coups de repli"),
                 })
        {
            var now = Get(recent, key);
            var before = Get(usual, key);
            if (now.Opportunities < ReportStats.MinOccasions)
                continue;
            var rate = now.Value / now.Opportunities;
            var usualRate = before.Opportunities > 0 ? before.Value / before.Opportunities : (double?)null;
            var rose = usualRate is { } u
                       && ReportStats.CompareRates(before.Value, before.Opportunities, now.Value, now.Opportunities, Polarity.LowerIsBetter) == Trend.Worse
                       && rate - u >= settings.MinRise;
            if (!rose && rate < high)
                continue;
            var compared = usualRate is { } usualValue && before.Opportunities >= ReportStats.MinOccasions
                ? $" contre {Percent(usualValue)} d'habitude"
                : "";
            yield return new AlertFinding(rule, model, rate >= 2 * high ? AlertSeverity.Critical : AlertSeverity.Warning,
                $"{model} : {Percent(rate)} de {what}{compared}",
                $"{now.Value:0} décisions sur {now.Opportunities} ({Window()}). {MainErrors(recent, usual)}",
                Cases(rule == AlertRules.Errors ? MainError(recent, usual) ?? key : key));
        }

        foreach (var (rule, samplesNow, samplesBefore, what, unit) in new[]
                 {
                     (AlertRules.Latency, recent.Latencies, usual.Latencies, "Temps de réponse", "s"),
                     (AlertRules.Tokens, recent.Tokens, usual.Tokens, "Tokens lus par décision", ""),
                 })
        {
            if (ReportStats.CompareMeans(samplesBefore, samplesNow, Polarity.LowerIsBetter) != Trend.Worse)
                continue;
            var (now, _) = ReportStats.MeanVariance(samplesNow);
            var (before, _) = ReportStats.MeanVariance(samplesBefore);
            if (before <= 0 || now / before < settings.MinRatio)
                continue;
            string Show(double v) => unit == "s" ? $"{v / 1000:0.0} s" : $"{v:0}";
            yield return new AlertFinding(rule, model, AlertSeverity.Warning,
                $"{model} : {what.ToLowerInvariant()} ×{now / before:0.0} ({Show(now)} contre {Show(before)})",
                rule == AlertRules.Latency
                    ? $"Moyenne par décision sur {samplesNow.Count} places ({Window()}), contre {samplesBefore.Count} places avant. Le fournisseur ralentit, ou les réponses s'allongent."
                    : $"Moyenne par décision sur {samplesNow.Count} places ({Window()}), contre {samplesBefore.Count} places avant. Le coût suit : vérifier le prompt, la mémoire ou le cache.");
        }
    }

    /// <summary>The kind of error that grew the most, to say what to fix.</summary>
    private static string? MainError(ModelWindow recent, ModelWindow usual)
    {
        double Rate(ModelWindow w, string key) => w.Tallies.GetValueOrDefault(key) is { Opportunities: > 0 } t ? t.Value / t.Opportunities : 0;
        return DecisionErrors.Kinds
            .Select(k => (Kind: k, Rise: Rate(recent, k) - Rate(usual, k), Now: Rate(recent, k)))
            .Where(x => x.Now > 0)
            .OrderByDescending(x => x.Rise).ThenByDescending(x => x.Now)
            .Select(x => x.Kind)
            .FirstOrDefault();
    }

    private static string MainErrors(ModelWindow recent, ModelWindow usual)
    {
        var kinds = DecisionErrors.Kinds
            .Select(k => (Kind: k, Tally: recent.Tallies.GetValueOrDefault(k)))
            .Where(x => x.Tally is { Value: > 0 })
            .OrderByDescending(x => x.Tally!.Value)
            .Take(3)
            .Select(x => $"{ErrorLabel(x.Kind)} {x.Tally!.Value:0}")
            .ToList();
        return kinds.Count == 0 ? "" : $"Surtout : {string.Join(", ", kinds)}.";
    }

    public static string ErrorLabel(string kind) => kind switch
    {
        DecisionErrors.Unreadable => "réponse illisible",
        DecisionErrors.Truncated => "réponse coupée",
        DecisionErrors.Illegal => "coup interdit",
        DecisionErrors.Timeout => "délai dépassé",
        DecisionErrors.Provider => "erreur du fournisseur",
        DecisionErrors.Refusal => "refus du modèle",
        _ => "autre erreur",
    };

    private async Task<IEnumerable<AlertFinding>> FailedMatchesAsync(ArenaDbContext db, DateTime since, DateTime now, CancellationToken ct)
    {
        var failed = await db.Matches.AsNoTracking()
            .Where(m => (m.Status == MatchStatus.Aborted || m.Status == MatchStatus.Failed)
                        && (m.EndedAt ?? m.CreatedAt) >= since && (m.EndedAt ?? m.CreatedAt) <= now)
            .Select(m => new { m.Number, m.Status, m.Reason, m.Error })
            .ToListAsync(ct);
        if (failed.Count < settings.FailedMatches)
            return [];
        var reasons = failed
            .GroupBy(m => Shorten(m.Reason ?? m.Error ?? (m.Status == MatchStatus.Aborted ? "arrêtée" : "échouée")))
            .OrderByDescending(g => g.Count())
            .Take(3)
            .Select(g => $"{g.Key} ({g.Count()})");
        return
        [
            new AlertFinding(AlertRules.FailedMatches, null, failed.Count >= 2 * settings.FailedMatches ? AlertSeverity.Critical : AlertSeverity.Warning,
                $"{failed.Count} parties arrêtées ou échouées ({Window()})",
                $"Parties {string.Join(", ", failed.OrderBy(m => m.Number).Take(8).Select(m => $"#{m.Number}"))}. Raisons : {string.Join(" ; ", reasons)}.",
                "#/admin"),
        ];
    }

    /// <summary>
    /// A model that passes fewer scenarios than in the previous run at the same code version:
    /// the arena did not change, the model did.
    /// </summary>
    private async Task<IEnumerable<AlertFinding>> ScenarioDriftAsync(ArenaDbContext db, DateTime since, CancellationToken ct)
    {
        var runs = await db.EvalRuns.AsNoTracking()
            .Where(r => r.Status == EvalRunStatus.Completed && r.Version != null && r.Version != "dev" && r.EndedAt != null)
            .OrderByDescending(r => r.EndedAt)
            .Select(r => new { r.Id, r.Number, r.Version, r.EndedAt })
            .Take(20)
            .ToListAsync(ct);
        var latest = runs.FirstOrDefault();
        if (latest is null || latest.EndedAt < since)
            return [];
        var previous = runs.Skip(1).FirstOrDefault(r => r.Version == latest.Version);
        if (previous is null)
            return [];
        var trials = await db.EvalTrials.AsNoTracking()
            .Where(t => t.RunId == latest.Id || t.RunId == previous.Id)
            .Select(t => new { t.RunId, t.Model, t.ScenarioId, t.Passed })
            .ToListAsync(ct);
        var findings = new List<AlertFinding>();
        foreach (var model in trials.Select(t => t.Model).Distinct().Order(StringComparer.Ordinal))
        {
            // Only the scenarios both runs asked, so that a new scenario is not taken for a drop.
            var shared = trials.Where(t => t.Model == model).GroupBy(t => t.ScenarioId)
                .Where(g => g.Any(t => t.RunId == latest.Id) && g.Any(t => t.RunId == previous.Id))
                .SelectMany(g => g).ToList();
            var now = shared.Where(t => t.RunId == latest.Id).ToList();
            var before = shared.Where(t => t.RunId == previous.Id).ToList();
            if (now.Count == 0 || before.Count == 0)
                continue;
            double nowRate = now.Count(t => t.Passed) / (double)now.Count, beforeRate = before.Count(t => t.Passed) / (double)before.Count;
            if (beforeRate - nowRate < settings.ScenarioDrop
                || ReportStats.CompareRates(before.Count(t => t.Passed), before.Count, now.Count(t => t.Passed), now.Count, Polarity.HigherIsBetter) != Trend.Worse)
                continue;
            findings.Add(new AlertFinding(AlertRules.ScenarioDrift, model, AlertSeverity.Warning,
                $"{model} réussit moins les scénarios à code égal : {Percent(nowRate)} contre {Percent(beforeRate)}",
                $"Exécution #{latest.Number} contre #{previous.Number}, même version du code ({latest.Version}), {now.Count} essais. " +
                "Le fournisseur a sans doute changé le modèle.",
                "#/admin"));
        }
        return findings;
    }

    /// <summary>Runs the checks, keeps what they found and sends the new alerts. Returns the new ones.</summary>
    public async Task<IReadOnlyList<AlertFinding>> CheckAsync(CancellationToken ct = default)
    {
        var findings = await FindAsync(ct);
        var now = time.GetUtcNow().UtcDateTime;
        var fresh = new List<AlertFinding>();
        await using (var db = await contexts.CreateDbContextAsync(ct))
        {
            var keys = findings.Select(f => f.Key).ToList();
            var known = (await db.Alerts.Where(a => keys.Contains(a.Key)).ToListAsync(ct))
                .GroupBy(a => a.Key).ToDictionary(g => g.Key, g => g.OrderByDescending(a => a.LastSeenAt).First());
            foreach (var finding in findings)
            {
                if (known.TryGetValue(finding.Key, out var alert) && now - alert.LastSeenAt <= settings.Repeat)
                {
                    // Still true: the same alert, brought up to date, without a new message.
                    alert.LastSeenAt = now;
                    alert.Seen++;
                    alert.Title = finding.Title;
                    alert.Detail = finding.Detail;
                    alert.Severity = finding.Severity;
                    continue;
                }
                db.Alerts.Add(new AlertEntity
                {
                    Id = Guid.NewGuid(), Key = finding.Key, Rule = finding.Rule, Model = finding.Model, Severity = finding.Severity,
                    Title = finding.Title, Detail = finding.Detail, Link = finding.Link, CreatedAt = now, LastSeenAt = now, Seen = 1,
                });
                fresh.Add(finding);
            }
            await db.SaveChangesAsync(ct);
        }
        _lastCheck = now;
        foreach (var finding in fresh)
            await NotifyAsync(finding, ct);
        if (fresh.Count > 0)
            logger.LogWarning("{Count} new alert(s): {Titles}", fresh.Count, string.Join(" | ", fresh.Select(f => f.Title)));
        return fresh;
    }

    /// <summary>Sends an alert to the administrator's Discord; a failure is only logged.</summary>
    public async Task NotifyAsync(AlertFinding finding, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(settings.DiscordWebhookUrl))
            return;
        try
        {
            var icon = finding.Severity == AlertSeverity.Critical ? "🚨" : "⚠️";
            var link = string.IsNullOrWhiteSpace(settings.SiteUrl) ? "" : $"\n{settings.SiteUrl.TrimEnd('/')}/#/admin";
            var body = new JsonObject
            {
                ["content"] = $"{icon} **{finding.Title}**\n{finding.Detail}{link}",
                ["allowed_mentions"] = new JsonObject { ["parse"] = new JsonArray() },
            };
            using var request = new HttpRequestMessage(HttpMethod.Post, settings.DiscordWebhookUrl)
            {
                Content = new StringContent(body.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }),
                    System.Text.Encoding.UTF8, "application/json"),
            };
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
                logger.LogWarning("Discord refused the alert: {Status}.", (int)response.StatusCode);
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(e, "The alert could not be sent to Discord.");
        }
    }

    public async Task<AlertsView> ListAsync(int limit = 50, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var alerts = await db.Alerts.AsNoTracking().OrderByDescending(a => a.LastSeenAt).Take(Math.Clamp(limit, 1, 200)).ToListAsync(ct);
        var unread = await db.Alerts.CountAsync(a => a.AcknowledgedAt == null, ct);
        // Found by the latest check: seen at that check (a second of margin for the clock).
        var active = _lastCheck?.AddSeconds(-1);
        return new AlertsView(
            alerts.Select(a => new AlertView(a.Id, a.Rule, a.Model, a.Severity, a.Title, a.Detail, a.Link, a.CreatedAt, a.LastSeenAt, a.Seen,
                a.AcknowledgedAt, a.LastSeenAt >= active)).ToList(),
            unread, _lastCheck, !string.IsNullOrWhiteSpace(settings.DiscordWebhookUrl));
    }

    /// <summary>Marks one alert as read, or every one when <paramref name="id"/> is null.</summary>
    public async Task<int> AcknowledgeAsync(Guid? id, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var now = time.GetUtcNow().UtcDateTime;
        var alerts = await db.Alerts.Where(a => a.AcknowledgedAt == null && (id == null || a.Id == id)).ToListAsync(ct);
        alerts.ForEach(a => a.AcknowledgedAt = now);
        await db.SaveChangesAsync(ct);
        return alerts.Count;
    }

    private string Window() => settings.Window.TotalHours <= 48
        ? $"dernières {settings.Window.TotalHours:0} h"
        : $"derniers {settings.Window.TotalDays:0} jours";

    private static string Percent(double rate) => (rate * 100).ToString(rate < 0.1 ? "0.0" : "0", CultureInfo.GetCultureInfo("fr-FR")) + " %";

    private static string Shorten(string text) => text.Length <= 80 ? text : text[..77] + "…";
}

/// <summary>Runs the checks of <see cref="ArenaMonitor"/> regularly.</summary>
public sealed class MonitorScheduler(ArenaMonitor monitor, MonitorSettings settings, ILogger<MonitorScheduler> logger, TimeProvider time) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!settings.Enabled)
            return;
        // Let the start-up work (migrations, indicators computed again) finish first.
        await Task.Delay(TimeSpan.FromMinutes(2), time, stoppingToken);
        using var timer = new PeriodicTimer(settings.Every, time);
        do
        {
            try
            {
                await monitor.CheckAsync(stoppingToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogError(e, "The arena's checks failed.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
