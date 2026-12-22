using AiArena.Core.Agents;
using AiArena.Core.Games;
using AiArena.Core.Matches;
using Microsoft.EntityFrameworkCore;

namespace AiArena.Orchestration.Persistence;

/// <param name="Role">Role and team as the engine reports them in each seat's private state.</param>
public sealed record SeatOutcome(string? Role, string? Team, bool Won);

/// <param name="Fallbacks">Decisions where the model never gave a valid answer.</param>
public sealed record ModelStats(string Model, int Games, int Wins, decimal CostUsd, int Fallbacks)
{
    public double WinRate => Games == 0 ? 0 : (double)Wins / Games;
}

public sealed record ModelRoleStats(string Model, string Role, int Games, int Wins)
{
    public double WinRate => Games == 0 ? 0 : (double)Wins / Games;
}

/// <summary>Sum of one behaviour indicator of a seat: <see cref="Value"/> over <see cref="Opportunities"/> occasions.</summary>
/// <param name="Occasions">The decisions it rests on; null for averages and for seats computed before they were kept.</param>
public sealed record BehaviorTally(double Value, int Opportunities, IReadOnlyList<MetricOccasion>? Occasions = null);

/// <summary>
/// One decision a behaviour indicator rests on, with what the player did and thought, to read
/// it or open the replay right there.
/// </summary>
/// <param name="Action">Index of the decision in the match: the replay opens at it.</param>
/// <param name="Occurred">Whether this decision shows the behaviour.</param>
public sealed record BehaviorCase(
    Guid MatchId,
    long Number,
    bool Ranked,
    DateTime? PlayedAt,
    int Seat,
    string SeatName,
    string Model,
    string? Role,
    int Action,
    int? Round,
    bool Occurred,
    string Kind,
    int? Target,
    string? TargetName,
    string? Text,
    string? Thought,
    bool IsFallback,
    IReadOnlyList<string> Errors);

/// <param name="Total">Cases matching the filters, of which <see cref="Cases"/> holds the newest.</param>
/// <param name="SeatsWithoutReferences">Seats with this indicator computed before decisions were kept: they are counted in the leaderboard but cannot be listed.</param>
public sealed record BehaviorCases(int Total, IReadOnlyList<BehaviorCase> Cases, int SeatsWithoutReferences);


/// <summary>
/// One behaviour indicator of a model, pooled over its seats: <see cref="Rate"/> is a share of
/// occasions for a count, an average per occasion for tokens or milliseconds.
/// </summary>
/// <param name="Role">Null: every role. Only the indicators all games share are also given by role.</param>
/// <param name="Games">Seats (matches) that had at least one occasion.</param>
public sealed record BehaviorStats(string Model, string? Role, string Key, double Value, int Opportunities, int Games)
{
    public double Rate => Opportunities == 0 ? 0 : Value / Opportunities;
}

/// <summary>
/// Reads and writes matches. Each call uses its own short-lived context. One orchestrator
/// writes at a time: the arena runs a single channel.
/// </summary>
public sealed class MatchStore(IDbContextFactory<ArenaDbContext> contexts)
{
    /// <summary>Model of a simulated seat: random moves, no AI.</summary>
    public const string SimulatedModel = "random";

    /// <summary>The code running: written on each match at its start.</summary>
    public string? Version { get; init; }

    /// <summary>
    /// Matches with a simulated seat are kept but never shown: not listed, not aired, not in
    /// the leaderboard. Spectators then only see AIs playing.
    /// </summary>
    public bool HideSimulated { get; init; }

    /// <summary>Whether spectators may see this match (its seats must be loaded).</summary>
    public bool IsVisible(MatchEntity match) =>
        !HideSimulated || !match.Seats.Any(s => s.Model.Equals(SimulatedModel, StringComparison.OrdinalIgnoreCase));

    private IQueryable<MatchEntity> Visible(IQueryable<MatchEntity> matches) =>
        HideSimulated ? matches.Where(m => !m.Seats.Any(s => s.Model == SimulatedModel)) : matches;

    /// <summary>
    /// Brings the schema up to date: migrations on PostgreSQL; on SQLite the schema is only
    /// created, so delete the development database when the model changes.
    /// </summary>
    public async Task EnsureCreatedAsync(CancellationToken ct = default)
    {
        // Several hosted services start at once: only one may create the schema.
        await _schemaLock.WaitAsync(ct);
        try
        {
            if (_schemaReady)
                return;
            await using var db = await contexts.CreateDbContextAsync(ct);
            // PostgreSQL (production) is versioned by migrations; SQLite (development, tests)
            // is created from the model.
            if (db.Database.IsNpgsql())
                await db.Database.MigrateAsync(ct);
            else
                await db.Database.EnsureCreatedAsync(ct);
            _schemaReady = true;
        }
        finally
        {
            _schemaLock.Release();
        }
    }

    private readonly SemaphoreSlim _schemaLock = new(1, 1);
    private bool _schemaReady;

    public async Task<long> CountAsync(CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await db.Matches.LongCountAsync(ct);
    }

    public async Task<MatchEntity> ScheduleAsync(MatchPlan plan, DateTime now, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var number = await db.Matches.AnyAsync(ct) ? await db.Matches.MaxAsync(m => m.Number, ct) + 1 : 1;
        var match = new MatchEntity
        {
            Id = Guid.NewGuid(),
            Number = number,
            GameType = plan.Configuration.GameType,
            Status = MatchStatus.Scheduled,
            Ranked = plan.Ranked,
            MaxCostUsd = plan.MaxCostUsd,
            ConfigurationJson = ArenaJson.Serialize(plan.Configuration),
            CreatedAt = now,
            Seats = plan.Seats.Select((s, i) => new SeatEntity
            {
                Seat = i,
                Model = s.Model,
                Personality = s.Personality,
                Memory = s.Memory,
                Language = s.Language,
            }).ToList(),
        };
        db.Matches.Add(match);
        await db.SaveChangesAsync(ct);
        return match;
    }

    public async Task<int> CountAsync(MatchStatus status, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await db.Matches.CountAsync(m => m.Status == status, ct);
    }

    /// <summary>Oldest match left running by a crash or a shutdown.</summary>
    public Task<MatchEntity?> FindInterruptedAsync(CancellationToken ct = default) => FirstAsync(MatchStatus.Running, ct);

    public Task<MatchEntity?> NextScheduledAsync(CancellationToken ct = default) => FirstAsync(MatchStatus.Scheduled, ct);

    /// <summary>
    /// Takes a played match out of the channel queue without showing it: it counts as
    /// broadcast, so it can still come back as a replay. False when it is not queued.
    /// </summary>
    public async Task<bool> DropFromBroadcastAsync(Guid id, DateTime now, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var match = await db.Matches.SingleOrDefaultAsync(m => m.Id == id && m.Status == MatchStatus.Completed && m.BroadcastCount == 0, ct);
        if (match is null)
            return false;
        match.BroadcastCount = 1;
        match.LastBroadcastAt = now;
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Removes a planned match from the queue. False when it is not planned (any more).</summary>
    public async Task<bool> CancelScheduledAsync(Guid id, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var match = await db.Matches.Include(m => m.Seats).SingleOrDefaultAsync(m => m.Id == id && m.Status == MatchStatus.Scheduled, ct);
        if (match is null)
            return false;
        db.Matches.Remove(match);
        await db.SaveChangesAsync(ct);
        return true;
    }

    private async Task<MatchEntity?> FirstAsync(MatchStatus status, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await db.Matches.AsNoTracking().Include(m => m.Seats.OrderBy(s => s.Seat))
            .Where(m => m.Status == status).OrderBy(m => m.Number).FirstOrDefaultAsync(ct);
    }

    public async Task<MatchEntity?> GetAsync(Guid id, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await db.Matches.AsNoTracking().Include(m => m.Seats.OrderBy(s => s.Seat)).FirstOrDefaultAsync(m => m.Id == id, ct);
    }

    public async Task<IReadOnlyList<MatchEntity>> ListAsync(MatchStatus status, int count, bool newestFirst, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var query = db.Matches.AsNoTracking().Include(m => m.Seats.OrderBy(s => s.Seat)).Where(m => m.Status == status);
        // Completed matches are what spectators browse; the other states are the operator's.
        if (status == MatchStatus.Completed)
            query = Visible(query);
        query = newestFirst ? query.OrderByDescending(m => m.Number) : query.OrderBy(m => m.Number);
        return await query.Take(count).ToListAsync(ct);
    }

    public static MatchPlan PlanOf(MatchEntity match) => new(
        ArenaJson.Deserialize<GameConfiguration>(match.ConfigurationJson),
        match.Seats.OrderBy(s => s.Seat).Select(s => new SeatPlan(s.Model, s.Personality, s.Memory, s.Language)).ToList(),
        match.Ranked,
        match.MaxCostUsd);

    public async Task MarkRunningAsync(Guid id, IReadOnlyList<AgentDescriptor> agents, DateTime now, bool resumed, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var match = await db.Matches.Include(m => m.Seats).SingleAsync(m => m.Id == id, ct);
        match.Status = MatchStatus.Running;
        match.StartedAt ??= now;
        match.Version ??= Version;
        if (resumed)
            match.Resumes++;
        foreach (var seat in match.Seats)
            seat.AgentJson = ArenaJson.Serialize(agents[seat.Seat]);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Saves a batch of actions and events and the running totals in one transaction.</summary>
    public async Task AppendAsync(Guid id, MatchProgress progress, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var match = await db.Matches.Include(m => m.Seats).SingleAsync(m => m.Id == id, ct);

        db.Actions.AddRange(progress.NewActions.Select(a => new ActionEntity
        {
            MatchId = id,
            Index = a.Index,
            Actor = a.Action.Actor,
            Kind = a.Action.Kind,
            IsFallback = a.IsFallback,
            Json = ArenaJson.Serialize(a),
        }));
        db.Events.AddRange(progress.NewEvents.Select(e => new EventEntity
        {
            MatchId = id,
            Sequence = e.Sequence,
            Round = e.Round,
            Type = e.Type,
            TimeMs = e.TimeMs,
            Json = ArenaJson.Serialize(e),
        }));

        foreach (var action in progress.NewActions)
        {
            var seat = match.Seats.Single(s => s.Seat == action.Action.Actor);
            seat.CostUsd += action.Usage?.CostUsd ?? 0;
            seat.Calls += action.Usage?.Calls ?? 0;
            if (action.IsFallback)
                seat.Fallbacks++;
        }

        var spent = progress.Spent;
        match.CostUsd = spent.CostUsd;
        match.Calls = spent.Calls;
        match.UnpricedCalls = spent.UnpricedCalls;
        match.InputTokens = spent.InputTokens;
        match.OutputTokens = spent.OutputTokens;
        match.CacheReadTokens = spent.CacheReadTokens;
        match.CacheWriteTokens = spent.CacheWriteTokens;
        match.ActionCount += progress.NewActions.Count;
        match.EventCount += progress.NewEvents.Count;
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<RecordedAction>> LoadActionsAsync(Guid id, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var rows = await db.Actions.AsNoTracking().Where(a => a.MatchId == id).OrderBy(a => a.Index).Select(a => a.Json).ToListAsync(ct);
        return rows.Select(ArenaJson.Deserialize<RecordedAction>).ToList();
    }

    public async Task<IReadOnlyList<GameEvent>> LoadEventsAsync(Guid id, int fromSequence = 0, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var rows = await db.Events.AsNoTracking().Where(e => e.MatchId == id && e.Sequence >= fromSequence)
            .OrderBy(e => e.Sequence).Select(e => e.Json).ToListAsync(ct);
        return rows.Select(ArenaJson.Deserialize<GameEvent>).ToList();
    }

    /// <param name="behavior">Behaviour indicators of every seat (BehaviorMetrics); null: computed later by <see cref="BackfillBehaviorAsync"/>.</param>
    /// <param name="behaviorVersion">Version of their definitions (BehaviorMetrics.VersionOf).</param>
    public async Task CompleteAsync(Guid id, GameResult result, IReadOnlyList<SeatOutcome> seats, bool replayVerified, DateTime now,
        CancellationToken ct = default, IReadOnlyList<SeatMetric>? behavior = null, int behaviorVersion = 0)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var match = await db.Matches.Include(m => m.Seats).SingleAsync(m => m.Id == id, ct);
        match.Status = MatchStatus.Completed;
        match.Outcome = result.Outcome;
        match.Reason = result.Reason;
        match.ReplayVerified = replayVerified;
        match.EndedAt = now;
        foreach (var seat in match.Seats)
        {
            seat.Role = seats[seat.Seat].Role;
            seat.Team = seats[seat.Seat].Team;
            seat.Won = seats[seat.Seat].Won;
            if (behavior is not null)
            {
                seat.BehaviorJson = BehaviorJsonOf(behavior, seat.Seat);
                seat.BehaviorVersion = behaviorVersion;
            }
        }
        await db.SaveChangesAsync(ct);
    }

    private static string BehaviorJsonOf(IReadOnlyList<SeatMetric> metrics, int seat) =>
        System.Text.Json.JsonSerializer.Serialize(
            metrics.Where(m => m.Seat == seat).ToDictionary(m => m.Key, m => new BehaviorTally(m.Value, m.Opportunities, m.Occasions)), CompactJson);

    // Stored once per seat: no indentation.
    private static readonly System.Text.Json.JsonSerializerOptions CompactJson = new(ArenaJson.Options) { WriteIndented = false };

    /// <summary>
    /// Computes again the behaviour indicators of completed matches that have none, or were
    /// computed with other definitions than the current ones (<paramref name="versionOf"/>, by
    /// game type), at most <paramref name="max"/> matches. Returns how many were computed.
    /// </summary>
    public async Task<int> BackfillBehaviorAsync(Func<string, int> versionOf, Func<MatchRecord, IReadOnlyList<SeatMetric>> compute,
        int max = 500, CancellationToken ct = default)
    {
        var ids = new List<(Guid Id, int Version)>();
        await using (var db = await contexts.CreateDbContextAsync(ct))
        {
            var completed = db.Matches.Where(m => m.Status == MatchStatus.Completed);
            foreach (var gameType in await completed.Select(m => m.GameType).Distinct().ToListAsync(ct))
            {
                var version = versionOf(gameType);
                ids.AddRange((await completed
                        .Where(m => m.GameType == gameType && m.Seats.Any(s => s.BehaviorJson == null || s.BehaviorVersion != version))
                        .OrderBy(m => m.Number).Select(m => m.Id).Take(max - ids.Count).ToListAsync(ct))
                    .Select(id => (id, version)));
                if (ids.Count >= max)
                    break;
            }
        }
        foreach (var (id, version) in ids)
        {
            // Written even when empty, with its version, so a match is never taken up again.
            var metrics = await LoadRecordAsync(id, ct) is { } record ? compute(record) : [];
            await using var db = await contexts.CreateDbContextAsync(ct);
            foreach (var seat in await db.Seats.Where(s => s.MatchId == id).ToListAsync(ct))
            {
                seat.BehaviorJson = BehaviorJsonOf(metrics, seat.Seat);
                seat.BehaviorVersion = version;
            }
            await db.SaveChangesAsync(ct);
        }
        return ids.Count;
    }

    public async Task EndAsync(Guid id, MatchStatus status, string error, DateTime now, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var match = await db.Matches.SingleAsync(m => m.Id == id, ct);
        match.Status = status;
        match.Error = error.Length <= 2000 ? error : error[..2000];
        match.EndedAt = now;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>A match and the decisions saved so far, whatever its status: to air it while it is played.</summary>
    public async Task<(MatchEntity Match, GameConfiguration Configuration, IReadOnlyList<RecordedAction> Actions)?> LoadProgressAsync(
        Guid id, CancellationToken ct = default)
    {
        if (await GetAsync(id, ct) is not { } match)
            return null;
        return (match, ArenaJson.Deserialize<GameConfiguration>(match.ConfigurationJson), await LoadActionsAsync(id, ct));
    }

    /// <summary>Rebuilds the full record of a completed match, e.g. to replay or broadcast it.</summary>
    public async Task<MatchRecord?> LoadRecordAsync(Guid id, CancellationToken ct = default)
    {
        var match = await GetAsync(id, ct);
        if (match is not { Status: MatchStatus.Completed })
            return null;
        var events = await LoadEventsAsync(id, 0, ct);
        var result = new GameResult(match.Outcome!, match.Seats.Where(s => s.Won == true).Select(s => s.Seat).ToList(), match.Reason!);
        return new MatchRecord(
            match.Id,
            ArenaJson.Deserialize<GameConfiguration>(match.ConfigurationJson),
            match.Seats.Select(s => ArenaJson.Deserialize<AgentDescriptor>(s.AgentJson!)).ToList(),
            await LoadActionsAsync(id, ct),
            events,
            result,
            DateTime.SpecifyKind(match.StartedAt!.Value, DateTimeKind.Utc),
            DateTime.SpecifyKind(match.EndedAt!.Value, DateTimeKind.Utc));
    }

    public async Task<int> CountUnbroadcastAsync(CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await Visible(db.Matches).CountAsync(m => m.Status == MatchStatus.Completed && m.BroadcastCount == 0, ct);
    }

    /// <summary>
    /// Next match for the channel: the oldest completed match never shown, otherwise, when
    /// <paramref name="replayWhenIdle"/>, the one shown least recently.
    /// </summary>
    /// <param name="replayLanguages">Languages reruns are taken from first; others only when none is in them.</param>
    /// <param name="liveStartedBefore">
    /// Also a match being played, never shown, started before this time (its lead over the
    /// broadcast); null: only completed matches.
    /// </param>
    public async Task<MatchEntity?> NextToBroadcastAsync(
        bool replayWhenIdle, CancellationToken ct = default, IReadOnlyCollection<string>? replayLanguages = null, DateTime? liveStartedBefore = null)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var matches = Visible(db.Matches.AsNoTracking()).Include(m => m.Seats.OrderBy(s => s.Seat));
        var completed = matches.Where(m => m.Status == MatchStatus.Completed);
        if (await completed.Where(m => m.BroadcastCount == 0).OrderBy(m => m.Number).FirstOrDefaultAsync(ct) is { } fresh)
            return fresh;
        if (liveStartedBefore is { } before
            && await matches.Where(m => m.Status == MatchStatus.Running && m.BroadcastCount == 0 && m.StartedAt != null && m.StartedAt <= before)
                .OrderBy(m => m.Number).FirstOrDefaultAsync(ct) is { } live)
            return live;
        if (!replayWhenIdle)
            return null;
        var oldest = completed.OrderBy(m => m.LastBroadcastAt).ThenBy(m => m.Number);
        if (replayLanguages is not null
            && await oldest.Where(m => m.Seats.Any(s => replayLanguages.Contains(s.Language))).FirstOrDefaultAsync(ct) is { } inLanguage)
            return inLanguage;
        return await oldest.FirstOrDefaultAsync(ct);
    }

    /// <summary>
    /// Gives a match stopped by its cost ceiling a higher one and marks it to be resumed where it
    /// stopped. Why it cannot be, or null.
    /// </summary>
    public async Task<string?> ReopenAbortedAsync(Guid id, decimal maxCostUsd, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var match = await db.Matches.SingleOrDefaultAsync(m => m.Id == id, ct);
        if (match is null)
            return "Partie introuvable.";
        if (match.Status != MatchStatus.Aborted)
            return "Seule une partie arrêtée par son plafond peut reprendre.";
        if (maxCostUsd <= match.CostUsd)
            return $"Le nouveau plafond doit dépasser ce que la partie a coûté ({match.CostUsd:0.####} $).";
        if (await db.Matches.AnyAsync(m => m.Status == MatchStatus.Running, ct))
            return "Une partie est en train de se jouer : réessayez après elle.";
        match.Status = MatchStatus.Running;
        match.MaxCostUsd = maxCostUsd;
        match.EndedAt = null;
        match.Error = null;
        await db.SaveChangesAsync(ct);
        return null;
    }

    /// <summary>Completed matches never shown yet, in the order they will air.</summary>
    public async Task<IReadOnlyList<MatchEntity>> ListUnbroadcastAsync(int count, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await Visible(db.Matches.AsNoTracking()).Include(m => m.Seats.OrderBy(s => s.Seat))
            .Where(m => m.Status == MatchStatus.Completed && m.BroadcastCount == 0)
            .OrderBy(m => m.Number).Take(count).ToListAsync(ct);
    }

    public async Task MarkBroadcastAsync(Guid id, DateTime now, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var match = await db.Matches.SingleAsync(m => m.Id == id, ct);
        match.BroadcastCount++;
        match.LastBroadcastAt = now;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Known cost of the matches, evaluation runs and highlight picks started since <paramref name="from"/>, whatever their status.</summary>
    public async Task<decimal> SpentSinceAsync(DateTime from, CancellationToken ct = default)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        // Summed client-side: SQLite cannot aggregate decimals. Evaluations spend the same budget.
        var costs = await db.Matches.Where(m => m.StartedAt >= from).Select(m => m.CostUsd).ToListAsync(ct);
        var evals = await db.EvalRuns.Where(r => r.StartedAt >= from).Select(r => r.CostUsd).ToListAsync(ct);
        // The model that picks the highlights of each match spends it too.
        var curations = await db.Curations.Where(c => c.CreatedAt >= from).Select(c => c.CostUsd).ToListAsync(ct);
        return costs.Sum() + evals.Sum() + curations.Sum();
    }

    public async Task<IReadOnlyList<ModelStats>> ModelStatsAsync(StatsFilter? filter = null, CancellationToken ct = default)
    {
        var seats = await CompletedSeatsAsync(filter ?? new StatsFilter(), ct);
        return seats.GroupBy(s => s.Model)
            .Select(g => new ModelStats(g.Key, g.Count(), g.Count(s => s.Won == true), g.Sum(s => s.CostUsd), g.Sum(s => s.Fallbacks)))
            .OrderByDescending(s => s.WinRate).ThenByDescending(s => s.Games)
            .ToList();
    }

    public async Task<IReadOnlyList<ModelRoleStats>> ModelRoleStatsAsync(StatsFilter? filter = null, CancellationToken ct = default)
    {
        var seats = await CompletedSeatsAsync(filter ?? new StatsFilter(), ct);
        return seats.GroupBy(s => (s.Model, Role: s.Role ?? "?"))
            .Select(g => new ModelRoleStats(g.Key.Model, g.Key.Role, g.Count(), g.Count(s => s.Won == true)))
            .OrderBy(s => s.Model).ThenBy(s => s.Role)
            .ToList();
    }

    /// <summary>
    /// Behaviour indicators by model, and by model and role for <paramref name="byRole"/> keys,
    /// over the same seats as the win rates.
    /// </summary>
    public async Task<IReadOnlyList<BehaviorStats>> BehaviorStatsAsync(StatsFilter? filter = null, IReadOnlyCollection<string>? byRole = null,
        CancellationToken ct = default)
    {
        var seats = await CompletedSeatsAsync(filter ?? new StatsFilter(), ct);
        var tallies = seats.Where(s => s.BehaviorJson is not null)
            .SelectMany(s => ArenaJson.Deserialize<Dictionary<string, BehaviorTally>>(s.BehaviorJson!)
                .Where(t => t.Value.Opportunities > 0)
                .Select(t => (s.Model, Role: s.Role ?? "?", t.Key, Tally: t.Value)))
            .ToList();
        static BehaviorStats Pool(string model, string? role, string key, IEnumerable<BehaviorTally> group)
        {
            var list = group.ToList();
            return new BehaviorStats(model, role, key, list.Sum(t => t.Value), list.Sum(t => t.Opportunities), list.Count);
        }
        var byModel = tallies.GroupBy(t => (t.Model, t.Key)).Select(g => Pool(g.Key.Model, null, g.Key.Key, g.Select(t => t.Tally)));
        var perRole = tallies.Where(t => byRole?.Contains(t.Key) == true).GroupBy(t => (t.Model, t.Role, t.Key))
            .Select(g => Pool(g.Key.Model, g.Key.Role, g.Key.Key, g.Select(t => t.Tally)));
        return byModel.Concat(perRole).OrderBy(s => s.Model).ThenBy(s => s.Role).ThenBy(s => s.Key, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// The decisions an indicator rests on, newest matches first, over the same seats as the
    /// leaderboard. <paramref name="occurred"/>: only those that show the behaviour (true), only
    /// those that do not (false), or both (null).
    /// </summary>
    /// <param name="seatName">Display name of a seat of a game type.</param>
    /// <param name="role">Only the seats that played this role; null: any.</param>
    public async Task<BehaviorCases> BehaviorCasesAsync(string key, StatsFilter? filter, bool? occurred, int limit,
        Func<string, int, string> seatName, CancellationToken ct = default, string? role = null)
    {
        var seats = await CompletedSeatsAsync(filter ?? new StatsFilter(), ct);
        var withKey = seats.Where(s => s.BehaviorJson is not null && (role is null || s.Role == role))
            .Select(s => (Seat: s, Tally: ArenaJson.Deserialize<Dictionary<string, BehaviorTally>>(s.BehaviorJson!).GetValueOrDefault(key)))
            .Where(x => x.Tally is { Opportunities: > 0 })
            .ToList();
        var without = withKey.Count(x => x.Tally!.Occasions is null);

        await using var db = await contexts.CreateDbContextAsync(ct);
        var ids = withKey.Select(x => x.Seat.MatchId).Distinct().ToList();
        var matches = await db.Matches.AsNoTracking().Where(m => ids.Contains(m.Id))
            .Select(m => new { m.Id, m.Number, m.Ranked, m.EndedAt, m.GameType }).ToDictionaryAsync(m => m.Id, ct);

        var all = withKey
            .SelectMany(x => (x.Tally!.Occasions ?? []).Where(o => occurred is null || o.Occurred == occurred).Select(o => (x.Seat, Occasion: o)))
            .OrderByDescending(c => matches[c.Seat.MatchId].Number).ThenBy(c => c.Occasion.Action)
            .ToList();
        var page = all.Take(Math.Clamp(limit, 1, 500)).ToList();

        var cases = new List<BehaviorCase>();
        foreach (var group in page.GroupBy(c => c.Seat.MatchId))
        {
            var indexes = group.Select(c => c.Occasion.Action).ToList();
            var actions = (await db.Actions.AsNoTracking().Where(a => a.MatchId == group.Key && indexes.Contains(a.Index)).Select(a => a.Json).ToListAsync(ct))
                .Select(ArenaJson.Deserialize<RecordedAction>).ToDictionary(a => a.Index);
            var match = matches[group.Key];
            foreach (var (seat, occasion) in group)
            {
                if (!actions.TryGetValue(occasion.Action, out var recorded))
                    continue;
                var action = recorded.Action;
                cases.Add(new BehaviorCase(match.Id, match.Number, match.Ranked, match.EndedAt, seat.Seat, seatName(match.GameType, seat.Seat),
                    seat.Model, seat.Role, occasion.Action, occasion.Round, occasion.Occurred, action.Kind, action.Target,
                    action.Target is { } target ? seatName(match.GameType, target) : null, action.Text, recorded.Thought,
                    recorded.IsFallback, recorded.Errors));
            }
        }
        // Grouping by match kept the matches in order; restore the order within the page.
        var order = page.Select((c, i) => (c.Seat.MatchId, c.Occasion.Action, i)).ToDictionary(x => (x.MatchId, x.Action), x => x.i);
        return new BehaviorCases(all.Count, cases.OrderBy(c => order.GetValueOrDefault((c.MatchId, c.Action))).ToList(), without);
    }

    private async Task<List<SeatEntity>> CompletedSeatsAsync(StatsFilter filter, CancellationToken ct)
    {
        await using var db = await contexts.CreateDbContextAsync(ct);
        var matches = Visible(db.Matches).Where(m => m.Status == MatchStatus.Completed);
        if (filter.Ranked is { } ranked)
            matches = matches.Where(m => m.Ranked == ranked);
        if (filter.GameType is { } game)
            matches = matches.Where(m => m.GameType == game);
        if (filter.Since is { } since)
            matches = matches.Where(m => m.EndedAt >= since);
        var seats = matches.SelectMany(m => m.Seats);
        if (filter.Model is { } model)
            seats = seats.Where(s => s.Model == model);
        if (filter.Language is { } language)
            seats = seats.Where(s => s.Language == language);
        if (filter.Memory is { } memory)
            seats = seats.Where(s => s.Memory == memory);
        if (filter.Personality is { } personality)
            seats = seats.Where(s => s.Personality == personality);
        return await seats.AsNoTracking().ToListAsync(ct);
    }
}

/// <summary>Filters of the leaderboard; null means any.</summary>
public sealed record StatsFilter(
    bool? Ranked = null,
    string? GameType = null,
    string? Model = null,
    string? Language = null,
    string? Memory = null,
    string? Personality = null,
    DateTime? Since = null);