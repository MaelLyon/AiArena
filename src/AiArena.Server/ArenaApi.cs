using System.Security.Cryptography;
using System.Text;
using AiArena.Core.Games;
using AiArena.Core.Matches;
using AiArena.Games;
using AiArena.Orchestration;
using AiArena.Orchestration.Broadcast;
using AiArena.Orchestration.Evals;
using AiArena.Orchestration.Persistence;
using AiArena.Orchestration.Reports;

namespace AiArena.Server;

public sealed record MatchSummary(
    Guid Id,
    long Number,
    string GameType,
    MatchStatus Status,
    bool Ranked,
    int Players,
    IReadOnlyList<string> Models,
    string? Outcome,
    DateTime? EndedAt,
    decimal CostUsd,
    int BroadcastCount)
{
    /// <param name="revealOutcome">False for matches not shown yet: their result would spoil them.</param>
    public static MatchSummary Of(MatchEntity m, bool revealOutcome = true) => new(
        m.Id, m.Number, m.GameType, m.Status, m.Ranked, m.Seats.Count,
        m.Seats.OrderBy(s => s.Seat).Select(s => s.Model).ToList(),
        revealOutcome ? m.Outcome : null, m.EndedAt, m.CostUsd, m.BroadcastCount);
}

public sealed record ChannelInfo(
    ChannelSnapshot Now,
    IReadOnlyList<MatchSummary> Upcoming,
    IReadOnlyList<MatchSummary> Recent,
    BudgetStatus Budget,
    string Language);

/// <param name="Ready">Played already and waiting for the channel; false: planned, not played yet.</param>
public sealed record QueuedMatch(Guid Id, long Number, bool Ready, bool Ranked, IReadOnlyList<string> Models);

/// <summary>The match the channel shows now.</summary>
public sealed record OnAirMatch(Guid Id, long Number, bool IsReplay, ChannelStatus Status, IReadOnlyList<string> Models);

/// <summary>The match being played (generated) now: it airs once finished.</summary>
public sealed record PlayingMatch(Guid Id, long Number, int Decisions, decimal CostUsd, DateTime? StartedAt, IReadOnlyList<string> Models);

/// <summary>A match stopped (cost ceiling, or a model that stopped answering), which can resume with a higher ceiling.</summary>
public sealed record StoppedMatch(Guid Id, long Number, decimal CostUsd, decimal? MaxCostUsd, int Players, int Decisions, DateTime? EndedAt, string? Reason);

/// <summary>A match that could not start, such as one with a model that does not answer.</summary>
public sealed record FailedMatch(long Number, string? Reason, DateTime? EndedAt);

public sealed record ResumeRequest(decimal MaxCostUsd);

/// <summary>The address of Twitch's return page, pasted by the administrator.</summary>
public sealed record TwitchReturn(string? Url);

/// <summary>The Twitch video delay of the bets, in seconds.</summary>
public sealed record BetDelayRequest(int Seconds);

public sealed record AdminStatus(
    string StartMode, int Pending, int MaxPending, bool CanAfford, BudgetStatus Budget,
    OnAirMatch? OnAir, PlayingMatch? Playing, IReadOnlyList<QueuedMatch> Queue, IReadOnlyList<StoppedMatch> Stopped,
    IReadOnlyList<FailedMatch> Failed);

/// <param name="Behavior">Behaviour indicators computed from the transcripts, by model, and by model and role for the decisions' own.</param>
public sealed record StatsResponse(IReadOnlyList<ModelStats> Models, IReadOnlyList<ModelRoleStats> Roles, IReadOnlyList<BehaviorStats> Behavior);

/// <summary>A highlight of an aired match, for a vertical short.</summary>
/// <param name="Item">Index of its item in the match's replay timeline.</param>
/// <param name="Always">The end of the match, rather than a moment in it.</param>
/// <param name="Language">The title's language, the channel's: the short and its caption speak it too.</param>
/// <param name="Rank">1 for the best moment a model picked in its match; null when picked by rules.</param>
/// <param name="Caption">The model's text to post with the short.</param>
public sealed record ShortHighlight(Guid MatchId, long Number, int Item, long TimeMs, string Title, bool Always, DateTime? AiredAt, string Language,
    int? Rank = null, string? Caption = null);

/// <summary>Read-only API for spectators.</summary>
public static class ArenaApi
{
    public static void MapArenaApi(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api").RequireRateLimiting("api");

        api.MapGet("/channel", async (ChannelState state, MatchStore store, BudgetGuard budget, ArenaSettings settings, CancellationToken ct) =>
        {
            var snapshot = state.Snapshot() with { Items = [] };
            // Ready matches air first, then the planned ones.
            var upcoming = (await store.ListUnbroadcastAsync(5, ct)).Select(m => MatchSummary.Of(m, revealOutcome: false))
                .Concat((await store.ListAsync(MatchStatus.Scheduled, 5, newestFirst: false, ct)).Select(m => MatchSummary.Of(m)))
                .Take(6).ToList();
            var recent = (await store.ListAsync(MatchStatus.Completed, 20, newestFirst: true, ct))
                .Where(m => m.BroadcastCount > 0 && m.Id != snapshot.Match?.MatchId)
                .Take(8).Select(m => MatchSummary.Of(m)).ToList();
            // The site and the stream speak the channel's first language when nothing else decides.
            return new ChannelInfo(snapshot, upcoming, recent, await budget.GetStatusAsync(ct), settings.EffectiveLanguages[0]);
        });

        api.MapGet("/matches", async (MatchStore store, int? limit, CancellationToken ct) =>
            (await store.ListAsync(MatchStatus.Completed, Math.Clamp(limit ?? 50, 1, 500), newestFirst: true, ct))
                .Select(m => MatchSummary.Of(m, revealOutcome: m.BroadcastCount > 0)));

        api.MapGet("/matches/{id:guid}/timeline", async (Guid id, MatchStore store, GameRegistry registry, GameModuleCatalog games, HttpContext context, CancellationToken ct) =>
        {
            var match = await store.GetAsync(id, ct);
            var record = match is null || !store.IsVisible(match) ? null : await store.LoadRecordAsync(id, ct);
            if (record is null)
                return Results.NotFound();
            // A finished match never changes: browsers and proxies may keep it.
            context.Response.Headers.CacheControl = "public, max-age=86400";
            var timeline = TimelineBuilder.Build(match!, record, registry.Get(match!.GameType));
            // Paced as on the channel, so a replay plays as it aired.
            return Results.Ok(games.Find(match.GameType) is { } module ? TimelinePacer.Pace(timeline, module.ReadingTime) : timeline);
        });

        api.MapGet("/stats", async (MatchStore store, bool? ranked, string? model, string? language, string? memory,
            string? personality, int? days, TimeProvider time, CancellationToken ct) =>
        {
            DateTime? since = days is > 0 ? time.GetUtcNow().UtcDateTime.AddDays(-days.Value) : null;
            var filter = new StatsFilter(ranked, null, Empty(model), Empty(language), Empty(memory), Empty(personality), since);
            return new StatsResponse(await store.ModelStatsAsync(filter, ct), await store.ModelRoleStatsAsync(filter, ct),
                await store.BehaviorStatsAsync(filter, DecisionMetrics.Keys, ct));
        });

        // Spectators who bet their channel points: the biggest bettors of each settled prediction.
        // sort: net (default), won, used, bets, wins.
        api.MapGet("/bettors", async (AiArena.Orchestration.Betting.BettorBoard board, string? sort, int? days, int? limit,
            TimeProvider time, CancellationToken ct) =>
        {
            DateTime? since = days is > 0 ? time.GetUtcNow().UtcDateTime.AddDays(-days.Value) : null;
            var order = Enum.TryParse<AiArena.Orchestration.Betting.BettorSort>(sort, ignoreCase: true, out var parsed)
                ? parsed : AiArena.Orchestration.Betting.BettorSort.Net;
            return await board.LeaderboardAsync(since, order, Math.Clamp(limit ?? 50, 1, 200), ct);
        });

        // A replay's link to share: link previews (Discord, X...) never see what follows "#", so
        // this page carries the preview tags, then opens the replay. No result in it: no spoiler.
        app.MapGet("/r/{id:guid}", async (Guid id, MatchStore store, ArenaSettings settings, HttpContext context, CancellationToken ct) =>
        {
            var match = await store.GetAsync(id, ct);
            if (match is null || !store.IsVisible(match) || match.BroadcastCount == 0)
                return Results.Redirect("/");
            var fr = settings.EffectiveLanguages[0].StartsWith("fr", StringComparison.OrdinalIgnoreCase);
            var models = string.Join(", ", AiArena.Orchestration.Twitch.StreamTitle.Models(match.Seats.Select(s => s.Model), fr));
            var origin = $"{context.Request.Scheme}://{context.Request.Host}";
            context.Response.Headers.CacheControl = "public, max-age=3600";
            return Results.Content(SharePage(
                fr ? $"Partie #{match.Number} : {match.Seats.Count} IA jouent au Loup-garou" : $"Game #{match.Number}: {match.Seats.Count} AIs play Werewolf",
                fr ? $"{models}. Qui sont les loups ? Revoyez la partie avec les rôles et les pensées des joueurs."
                    : $"{models}. Who are the werewolves? Watch the game again with the roles and the players' thoughts.",
                $"{origin}/og/card.png", $"{origin}/r/{id}", $"/#/replay/{id}", fr ? "fr" : "en"), "text/html; charset=utf-8");
        }).RequireRateLimiting("api");

        // Highlights of the matches played lately and aired, for vertical shorts
        // (#/short/{id}?at=item): where each one is in the match's replay timeline, and its title.
        // Reruns do not count: a daily run never films the same match again.
        // A match whose moments a model picked gives those (Rank 1 the best); the others, the rules'.
        api.MapGet("/highlights", async (MatchStore store, GameRegistry registry, GameModuleCatalog games, ArenaSettings settings,
            AiArena.Orchestration.Highlights.HighlightCurator curator, int? days, TimeProvider time, CancellationToken ct) =>
        {
            var since = time.GetUtcNow().UtcDateTime.AddDays(-Math.Clamp(days ?? 1, 1, 30));
            var language = settings.EffectiveLanguages[0];
            var highlights = new List<ShortHighlight>();
            var matches = (await store.ListAsync(MatchStatus.Completed, 40, newestFirst: true, ct))
                .Where(m => m.BroadcastCount > 0 && m.EndedAt >= since && store.IsVisible(m)).Take(15).ToList();
            var picked = await curator.MomentsAsync(matches.Select(m => m.Id), ct);
            foreach (var match in matches)
            {
                if (games.Find(match.GameType) is not { } module || await store.LoadRecordAsync(match.Id, ct) is not { } record)
                    continue;
                // Paced as the replay page plays it: the indexes are the short page's.
                var timeline = TimelinePacer.Pace(TimelineBuilder.Build(match, record, registry.Get(match.GameType)), module.ReadingTime);
                if (picked.TryGetValue(match.Id, out var moments))
                {
                    var bySequence = timeline.Items.Where(i => i.Event is not null).GroupBy(i => i.Event!.Sequence).ToDictionary(g => g.Key, g => g.First());
                    var rank = 0;
                    foreach (var moment in moments)
                        if (bySequence.TryGetValue(moment.Sequence, out var at))
                            highlights.Add(new ShortHighlight(match.Id, match.Number, at.Index, at.TimeMs, moment.Title, false, match.LastBroadcastAt,
                                language, ++rank, moment.Caption));
                    continue;
                }
                foreach (var item in timeline.Items)
                    if (item.Event is { } e && module.Highlight(e, language) is { } highlight)
                        highlights.Add(new ShortHighlight(match.Id, match.Number, item.Index, item.TimeMs, highlight.Title, highlight.Always, match.LastBroadcastAt, language));
            }
            return highlights;
        });

        // The live slot on now, or the next one; null when there is none.
        api.MapGet("/live-slot", (AiArena.Orchestration.LiveSlots slots) => slots.Next());

        // The channel's followers: how many, the goal, the newest (thanked on the stream).
        api.MapGet("/followers", (AiArena.Orchestration.Twitch.TwitchFollowers followers) => followers.Info());

        // Clips of the stream's highlights, newest first.
        api.MapGet("/clips", async (AiArena.Orchestration.Twitch.TwitchClips clips, int? limit, CancellationToken ct) =>
            await clips.RecentAsync(Math.Clamp(limit ?? 12, 1, 100), ct));

        // The latest winning bets, for the stream's ticker.
        api.MapGet("/bettors/recent", async (AiArena.Orchestration.Betting.BettorBoard board, int? limit, CancellationToken ct) =>
            await board.RecentWinsAsync(Math.Clamp(limit ?? 10, 1, 50), ct));

        // The decisions behind a behaviour indicator, to read them or open the replay right there.
        // occurred: true (the behaviour happened), false (it did not), absent (both).
        api.MapGet("/behavior/{key}", async (string key, MatchStore store, bool? ranked, string? model, string? language, string? memory,
            string? personality, string? role, int? days, bool? occurred, int? limit, TimeProvider time, CancellationToken ct) =>
        {
            DateTime? since = days is > 0 ? time.GetUtcNow().UtcDateTime.AddDays(-days.Value) : null;
            var filter = new StatsFilter(ranked, null, Empty(model), Empty(language), Empty(memory), Empty(personality), since);
            return await store.BehaviorCasesAsync(key, filter, occurred, limit ?? 100, GameCatalog.SeatName, ct, Empty(role));
        });
    }

    /// <summary>
    /// Endpoints for the operator, under /api/admin, protected by the X-Admin-Token header.
    /// They do not exist when Arena:AdminToken is not set.
    /// </summary>
    public static void MapAdminApi(this IEndpointRouteBuilder app, ArenaSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.AdminToken))
            return;
        var expected = SHA256.HashData(Encoding.UTF8.GetBytes(settings.AdminToken));
        var admin = app.MapGroup("/api/admin").RequireRateLimiting("admin").AddEndpointFilter(async (context, next) =>
        {
            var given = context.HttpContext.Request.Headers["X-Admin-Token"].ToString();
            // Hashes have the same length: the comparison takes the same time whatever was sent.
            return CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(given)), expected)
                ? await next(context)
                : Results.Unauthorized();
        });

        admin.MapGet("/status", async (MatchStore store, BudgetGuard budget, ChannelState channel, ArenaOrchestrator orchestrator, CancellationToken ct) =>
        {
            var status = await budget.GetStatusAsync(ct);
            var snapshot = channel.Snapshot();
            var onAir = snapshot.Match is { } aired
                ? new OnAirMatch(aired.MatchId, aired.Number, snapshot.IsReplay, snapshot.Status, aired.Seats.Select(s => s.Model).ToList())
                : null;
            var playing = orchestrator.CurrentMatchId is { } playingId && await store.GetAsync(playingId, ct) is { } p
                ? new PlayingMatch(p.Id, p.Number, p.ActionCount, p.CostUsd, p.StartedAt, p.Seats.Select(s => s.Model).ToList())
                : null;
            static QueuedMatch Queued(MatchEntity m, bool ready) =>
                new(m.Id, m.Number, ready, m.Ranked, m.Seats.OrderBy(s => s.Seat).Select(s => s.Model).ToList());
            var queue = (await store.ListUnbroadcastAsync(10, ct)).Select(m => Queued(m, true))
                .Concat((await store.ListAsync(MatchStatus.Scheduled, 10, newestFirst: false, ct)).Select(m => Queued(m, false)))
                .ToList();
            var stopped = (await store.ListAsync(MatchStatus.Aborted, 3, newestFirst: true, ct))
                .Select(m => new StoppedMatch(m.Id, m.Number, m.CostUsd, m.MaxCostUsd, m.Seats.Count, m.ActionCount, m.EndedAt, m.Error)).ToList();
            // Failures of the last day: an old one is no longer news.
            var since = DateTime.UtcNow.AddDays(-1);
            var failed = (await store.ListAsync(MatchStatus.Failed, 3, newestFirst: true, ct))
                .Where(m => m.EndedAt is null || m.EndedAt >= since)
                .Select(m => new FailedMatch(m.Number, m.Error, m.EndedAt)).ToList();
            return new AdminStatus(settings.IsOnDemand ? "on-demand" : "continuous", queue.Count(q => !q.Ready),
                settings.MaxPendingRequests, status.CanAfford(settings.Budget.MaxPerMatchUsd), status, onAir, playing, queue, stopped, failed);
        });

        // What a match can be set up with: player limits, the configured options an administrator may change.
        admin.MapGet("/setup", (GameModuleCatalog games) =>
        {
            var module = games.Get(settings.GameType);
            var definition = module.Definition;
            return new
            {
                gameType = definition.GameType,
                minPlayers = definition.MinPlayers,
                maxPlayers = definition.MaxPlayers,
                maxCostUsd = settings.Budget.MaxPerMatchUsd,
                maxCeilingUsd = ArenaOrchestrator.MaxCeilingUsd,
                languages = settings.EffectiveLanguages,
                knownLanguages = AiArena.Core.Agents.Llm.AgentProfile.KnownLanguages,
                options = module.SetupOptions.ToDictionary(k => k, k => settings.GameOptions.GetValueOrDefault(k)),
            };
        });

        admin.MapPost("/matches", async (
            [Microsoft.AspNetCore.Mvc.FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] MatchSetup? setup,
            ArenaOrchestrator orchestrator, MatchStore store, BudgetGuard budget, GameModuleCatalog games, CancellationToken ct) =>
        {
            var setupOptions = games.Get(settings.GameType).SetupOptions;
            var ceiling = setup?.MaxCostUsd ?? settings.Budget.MaxPerMatchUsd;
            if (ceiling > 0 && !(await budget.GetStatusAsync(ct)).CanAfford(ceiling))
                return Results.Conflict(new MatchRequestResult(false, await store.CountAsync(MatchStatus.Scheduled, ct),
                    $"Budget du jour ou du mois insuffisant pour un plafond de {ceiling:0.##} $."));
            if (setup?.Options?.Keys.FirstOrDefault(k => !setupOptions.Contains(k)) is { } unknown)
                return Results.BadRequest(new { message = $"L'option « {unknown} » ne se règle pas par partie." });
            var result = await orchestrator.RequestMatchAsync(setup, ct);
            return result.Accepted ? Results.Accepted(value: result) : Results.Conflict(result);
        });

        // Out of the queue: a planned match is deleted, a played one is not shown (still replayable).
        admin.MapDelete("/matches/{id:guid}", async (Guid id, MatchStore store, TimeProvider time, CancellationToken ct) =>
            await store.CancelScheduledAsync(id, ct) || await store.DropFromBroadcastAsync(id, time.GetUtcNow().UtcDateTime, ct)
                ? Results.NoContent()
                : Results.Conflict(new { message = "This match is not in the queue any more." }));

        admin.MapPost("/matches/{id:guid}/stop", (Guid id, ArenaOrchestrator orchestrator) =>
            orchestrator.StopCurrentMatch(id)
                ? Results.NoContent()
                : Results.Conflict(new { message = "This match is not being played any more." }));

        admin.MapPost("/matches/{id:guid}/resume", async (Guid id, ResumeRequest request, ArenaOrchestrator orchestrator, CancellationToken ct) =>
            await orchestrator.ResumeStoppedAsync(id, request.MaxCostUsd, ct) is { } error
                ? Results.Conflict(new { message = error })
                : Results.NoContent());

        admin.MapGet("/roster", (RosterService roster) => roster.View());

        admin.MapGet("/budget", (BudgetLimitsService limits) => limits.Current);

        admin.MapPut("/budget", async (BudgetLimits request, BudgetLimitsService limits, TimeProvider time, CancellationToken ct) =>
            await limits.SaveAsync(request, time.GetUtcNow().UtcDateTime, ct) is { } error
                ? Results.BadRequest(new { message = error })
                : Results.Ok(limits.Current));

        admin.MapPut("/roster", async (List<RosterItem> items, RosterService roster, TimeProvider time, CancellationToken ct) =>
            await roster.SaveAsync(items, time.GetUtcNow().UtcDateTime, ct) is { } error
                ? Results.BadRequest(new { message = error })
                : Results.Ok(roster.View()));

        // Frozen scenarios: real decisions put again to models, graded by code.
        admin.MapGet("/scenarios", async (ScenarioStatus? status, EvalService evals, CancellationToken ct) => await evals.ListAsync(status, ct));

        admin.MapPost("/scenarios", async (CreateScenarioRequest request, EvalService evals, CancellationToken ct) =>
        {
            var (scenario, error) = await evals.CreateFromMatchAsync(request.MatchId, request.Action, Empty(request.Indicator), ct);
            return scenario is null ? Results.BadRequest(new { message = error }) : Results.Ok(scenario);
        });

        admin.MapGet("/scenarios/{id:guid}", async (Guid id, EvalService evals, CancellationToken ct) =>
            await evals.GetAsync(id, ct) is { } scenario ? Results.Ok(scenario) : Results.NotFound());

        admin.MapGet("/scenarios/{id:guid}/prompt", async (Guid id, EvalService evals, CancellationToken ct) =>
            await evals.PromptAsync(id, ct) is { } prompt ? Results.Ok(prompt) : Results.NotFound());

        admin.MapPatch("/scenarios/{id:guid}", async (Guid id, ScenarioUpdate update, EvalService evals, CancellationToken ct) =>
            await evals.UpdateAsync(id, update, ct) is { } error
                ? Results.BadRequest(new { message = error })
                : Results.Ok(await evals.GetAsync(id, ct)));

        admin.MapDelete("/scenarios/{id:guid}", async (Guid id, EvalService evals, CancellationToken ct) =>
            await evals.DeleteAsync(id, ct) ? Results.NoContent() : Results.NotFound());

        admin.MapGet("/evals/settings", async (EvalService evals, CancellationToken ct) => await evals.GetSettingsAsync(ct));

        admin.MapPut("/evals/settings", async (EvalSettings request, EvalService evals, CancellationToken ct) =>
            await evals.SaveSettingsAsync(request, ct) is { } error
                ? Results.BadRequest(new { message = error })
                : Results.Ok(await evals.GetSettingsAsync(ct)));

        admin.MapGet("/evals", async (EvalService evals, CancellationToken ct) => await evals.RunsAsync(30, ct));

        admin.MapPost("/evals", async (EvalStartRequest request, EvalService evals, CancellationToken ct) =>
        {
            var (run, error) = await evals.StartAsync(request, "manual", ct);
            return run is null ? Results.Conflict(new { message = error }) : Results.Accepted(value: run);
        });

        admin.MapGet("/evals/{id:guid}", async (Guid id, EvalService evals, CancellationToken ct) =>
            await evals.RunAsync(id, ct) is { } run ? Results.Ok(run) : Results.NotFound());

        admin.MapGet("/evals/{id:guid}/trials", async (Guid id, Guid? scenario, string? model, EvalService evals, CancellationToken ct) =>
            await evals.TrialsAsync(id, scenario, Empty(model), ct));

        admin.MapPost("/evals/{id:guid}/stop", (Guid id, EvalService evals) =>
            evals.Stop(id) ? Results.NoContent() : Results.Conflict(new { message = "Cette exécution est déjà terminée." }));

        // Reports: frozen figures over a period, against the period before and between versions of the code.
        admin.MapGet("/reports", async (ReportService reports, CancellationToken ct) => await reports.ListAsync(ct));

        admin.MapGet("/reports/default-period", async (ReportService reports, CancellationToken ct) => await reports.DefaultPeriodAsync(ct));

        admin.MapPost("/reports", async (ReportRequest request, ReportService reports, CancellationToken ct) =>
        {
            var period = request.From is { } from && request.To is { } to ? new ReportPeriod(from.ToUniversalTime(), to.ToUniversalTime()) : await reports.DefaultPeriodAsync(ct);
            var (report, error) = await reports.GenerateAsync(ReportKinds.Manual, period.From, period.To, ct);
            return report is null ? Results.BadRequest(new { message = error }) : Results.Ok(report);
        });

        admin.MapGet("/reports/{id:guid}", async (Guid id, ReportService reports, CancellationToken ct) =>
            await reports.GetAsync(id, ct) is { } report ? Results.Ok(report) : Results.NotFound());

        admin.MapDelete("/reports/{id:guid}", async (Guid id, ReportService reports, CancellationToken ct) =>
            await reports.DeleteAsync(id, ct) ? Results.NoContent() : Results.NotFound());

        admin.MapGet("/reports/settings", async (ReportService reports, CancellationToken ct) => await reports.GetSettingsAsync(ct));

        admin.MapPut("/reports/settings", async (ReportSettings request, ReportService reports, CancellationToken ct) =>
        {
            await reports.SaveSettingsAsync(request, ct);
            return Results.Ok(await reports.GetSettingsAsync(ct));
        });

        // The explorable map of the arena, generated from the code by the tests (docs/architecture.md).
        admin.MapGet("/map", () =>
        {
            var file = Path.Combine(AppContext.BaseDirectory, "architecture-map.json");
            return File.Exists(file) ? Results.File(file, "application/json") : Results.NotFound();
        });

        // The models a provider offers, asked to the provider (cached an hour).
        admin.MapGet("/models/{provider}", async (string provider, AiArena.Providers.ModelLister lister, ILoggerFactory logs, CancellationToken ct) =>
        {
            try
            {
                return Results.Ok(await lister.ListAsync(provider, ct));
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or AiArena.Providers.ProviderException or HttpRequestException)
            {
                logs.CreateLogger("Admin").LogWarning(e, "Listing the models of {Provider} failed.", provider);
                return Results.BadRequest(new { message = e is AiArena.Providers.ProviderException or HttpRequestException
                    ? $"Le fournisseur « {provider} » n'a pas répondu." : e.Message });
            }
        });

        // The vertical shorts filmed by the workflow, newest first, with the text to post.
        admin.MapGet("/shorts", (AiArena.Orchestration.Highlights.ShortsLibrary shorts) => shorts.List());

        // One short (.mp4) or its caption (.txt), to watch or download.
        admin.MapGet("/shorts/{name}", (string name, AiArena.Orchestration.Highlights.ShortsLibrary shorts) =>
            shorts.PathOf(name) is { } path
                ? Results.File(path, name.EndsWith(".mp4", StringComparison.Ordinal) ? "video/mp4" : "text/plain; charset=utf-8", name, enableRangeProcessing: true)
                : Results.NotFound());

        admin.MapPost("/skip", (ChannelBroadcaster broadcaster) =>
            broadcaster.Skip() ? Results.NoContent() : Results.Conflict(new { message = "Nothing is on air." }));

        // Bets of the channel: settings and the last bets, never the platform's credentials.
        admin.MapGet("/betting", (AiArena.Orchestration.Betting.BettingService betting) => betting.Status());

        // How far the Twitch video runs behind the site: bets open and settle that much later.
        admin.MapPost("/betting/delay", async (BetDelayRequest request, AiArena.Orchestration.Betting.BettingService betting, CancellationToken ct) =>
        {
            if (request.Seconds is not (>= 0 and <= 120))
                return Results.BadRequest(new { message = "Délai entre 0 et 120 secondes." });
            await betting.SetVideoDelayAsync(TimeSpan.FromSeconds(request.Seconds), ct);
            return Results.Ok(betting.Status());
        });

        admin.MapGet("/twitch", (AiArena.Orchestration.Betting.TwitchConnection twitch) => twitch.Status);

        // Starts "Connect Twitch": the page to open, where the broadcaster allows the predictions.
        admin.MapPost("/twitch/connect", (AiArena.Orchestration.Betting.TwitchConnection twitch) =>
            twitch.StartAuthorization() is var (url, error) && url is not null ? Results.Ok(new { url }) : Results.Conflict(new { message = error }));

        // When the return page cannot load (a network that blocks the domain), the administrator
        // pastes the address Twitch sent the browser to: it carries the code and the state.
        admin.MapPost("/twitch/complete", async (TwitchReturn request, AiArena.Orchestration.Betting.TwitchConnection twitch, CancellationToken ct) =>
        {
            if (!Uri.TryCreate(request.Url?.Trim(), UriKind.Absolute, out var url))
                return Results.BadRequest(new { message = "Adresse illisible : collez l'adresse complète de la page de retour." });
            var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(url.Query);
            if (query.ContainsKey("error"))
                return Results.BadRequest(new { message = "Autorisation refusée sur Twitch." });
            return await twitch.CompleteAsync(query["code"].FirstOrDefault(), query["state"].FirstOrDefault(), ct) is { } problem
                ? Results.BadRequest(new { message = problem })
                : Results.Ok(twitch.Status);
        });

        // Twitch sends the broadcaster back here (TWITCH_REDIRECT_URI). Not behind the admin
        // token: the one-time state, issued to an administrator, proves the request.
        app.MapGet("/twitch/callback", async (string? code, string? state, string? error, AiArena.Orchestration.Betting.TwitchConnection twitch, CancellationToken ct) =>
        {
            var problem = error is not null ? "Autorisation refusée sur Twitch." : await twitch.CompleteAsync(code, state, ct);
            // A page, not a redirect: some phone browsers save a bare redirect as an empty file.
            var text = System.Net.WebUtility.HtmlEncode(problem ?? "Compte Twitch connecté : les prédictions sont autorisées.");
            return Results.Content(
                $"<!DOCTYPE html><html lang=\"fr\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\">"
                + $"<title>AI Arena · Twitch</title></head><body style=\"font-family:sans-serif;background:#0d0f1a;color:#eee;padding:2rem\">"
                + $"<h1>{(problem is null ? "✓" : "✗")} Twitch</h1><p>{text}</p><p><a style=\"color:#f4c165\" href=\"/#/admin\">Retour à l'administration</a></p></body></html>",
                "text/html; charset=utf-8");
        }).RequireRateLimiting("admin");
    }

    public sealed record ReportRequest(DateTime? From, DateTime? To);

    public sealed record CreateScenarioRequest(Guid MatchId, int Action, string? Indicator);

    /// <summary>A page that link previews read, and that browsers leave at once for <paramref name="target"/>.</summary>
    private static string SharePage(string title, string description, string image, string url, string target, string lang)
    {
        static string E(string text) => System.Net.WebUtility.HtmlEncode(text);
        return $"""
            <!DOCTYPE html><html lang="{lang}"><head><meta charset="utf-8">
            <title>{E(title)} · AI Arena</title>
            <meta name="description" content="{E(description)}">
            <meta property="og:type" content="website"><meta property="og:site_name" content="AI Arena">
            <meta property="og:title" content="{E(title)}"><meta property="og:description" content="{E(description)}">
            <meta property="og:image" content="{E(image)}"><meta property="og:image:width" content="1200"><meta property="og:image:height" content="630">
            <meta property="og:url" content="{E(url)}">
            <meta name="twitter:card" content="summary_large_image"><meta name="twitter:title" content="{E(title)}">
            <meta name="twitter:description" content="{E(description)}"><meta name="twitter:image" content="{E(image)}">
            <meta http-equiv="refresh" content="0;url={E(target)}">
            </head><body style="background:#07080f;color:#eee;font-family:sans-serif"><a style="color:#f4c165" href="{E(target)}">{E(title)}</a>
            <script>location.replace({System.Text.Json.JsonSerializer.Serialize(target)});</script></body></html>
            """;
    }

    private static string? Empty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
