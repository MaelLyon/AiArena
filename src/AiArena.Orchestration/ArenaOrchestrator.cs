using AiArena.Core.Agents;
using AiArena.Core.Games;
using AiArena.Core.Matches;
using AiArena.Orchestration.Persistence;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AiArena.Orchestration;

public enum CycleOutcome
{
    /// <summary>A match was played to the end.</summary>
    Completed,

    /// <summary>The match hit its cost ceiling.</summary>
    Aborted,

    /// <summary>A match was given up: too many interruptions, or its saved actions no longer replay.</summary>
    Failed,

    /// <summary>The match stopped on an error; it stays running and is resumed next cycle.</summary>
    Interrupted,

    /// <summary>Not enough budget left to start the next match.</summary>
    WaitingForBudget,

    /// <summary>Enough matches are ready and not broadcast yet.</summary>
    WaitingForBroadcast,

    /// <summary>On-demand mode: no match is queued.</summary>
    NothingRequested,
}

/// <summary>Answer to a request for a match in on-demand mode.</summary>
/// <param name="Accepted">False when the mode is continuous or the queue is full.</param>
/// <param name="Pending">Matches queued, this one included when accepted.</param>
/// <param name="Number">Number of the queued match, when accepted.</param>
public sealed record MatchRequestResult(bool Accepted, int Pending, string Message, long? Number = null);

/// <summary>
/// Plays matches one after another without human intervention: resumes a match interrupted
/// by a crash, keeps a queue of planned matches, checks the budget, runs the next match and
/// saves every batch of decisions as it goes. In on-demand mode the queue holds only the
/// matches an administrator asked for, and an interrupted match is resumed first.
/// </summary>
public sealed class ArenaOrchestrator(
    MatchStore store,
    LineupGenerator generator,
    IAgentFactory agentFactory,
    GameRegistry registry,
    BudgetGuard budget,
    ArenaSettings settings,
    TimeProvider time,
    ILogger<ArenaOrchestrator> logger,
    IHostApplicationLifetime? lifetime = null,
    ArenaMetrics? metrics = null,
    RosterService? roster = null,
    BudgetLimitsService? limits = null,
    IModelProbe? probe = null,
    GameModuleCatalog? games = null,
    ViewerWishes? wishes = null,
    IFloorArbiter? floorArbiter = null) : BackgroundService
{
    private readonly ulong _scheduleSeed = settings.Seed ?? (ulong)Random.Shared.NextInt64();

    // On-demand mode: wakes the loop when a match is queued; one request is queued at a time.
    private readonly SemaphoreSlim _wake = new(0);
    private readonly SemaphoreSlim _requestGate = new(1, 1);

    // The match being played, so that an administrator can stop it.
    private readonly Lock _currentLock = new();
    private (Guid Id, CancellationTokenSource Stop)? _current;

    /// <summary>The match being played now, if any.</summary>
    public Guid? CurrentMatchId { get { lock (_currentLock) return _current?.Id; } }

    /// <summary>
    /// Stops the match being played now: it ends as aborted, with what it cost so far, and is
    /// never broadcast. False when no match is being played, or another one is.
    /// </summary>
    public bool StopCurrentMatch(Guid id)
    {
        lock (_currentLock)
        {
            if (_current is not { } current || current.Id != id)
                return false;
            current.Stop.Cancel();
        }
        logger.LogWarning("Match {Id} stopped by an administrator.", id);
        return true;
    }

    /// <summary>Adds one match to the queue, in on-demand mode.</summary>
    public Task<MatchRequestResult> RequestMatchAsync(CancellationToken ct = default) => RequestMatchAsync(null, ct);

    /// <summary>Highest ceiling an administrator may give one match; the daily and monthly budgets still apply.</summary>
    public const decimal MaxCeilingUsd = 20m;

    /// <summary>Queues a match, set up by the administrator where <paramref name="setup"/> says so.</summary>
    public async Task<MatchRequestResult> RequestMatchAsync(MatchSetup? setup, CancellationToken ct = default)
    {
        if (!settings.IsOnDemand)
            return new(false, 0, "Matches run continuously: there is nothing to start.");
        await _requestGate.WaitAsync(ct);
        try
        {
            var queued = await store.CountAsync(MatchStatus.Scheduled, ct);
            if (queued >= settings.MaxPendingRequests)
                return new(false, queued, $"{queued} matches are already queued.");
            var number = await store.CountAsync(ct) + 1;
            var plan = generator.Create(_scheduleSeed, number, setup);
            if (setup is not null && CheckSetup(plan, setup) is { } error)
                return new(false, queued, error);
            if (await UnavailableModelAsync(plan, ct) is { } unavailable)
                return new(false, queued, unavailable);
            var (wished, used) = await WithWishesAsync(plan, setup, ct);
            var match = await store.ScheduleAsync(wished, Now, ct);
            await GrantAsync(used, match.Number);
            _wake.Release();
            logger.LogInformation("Match #{Number} requested ({Queued} queued).", match.Number, queued + 1);
            return new(true, queued + 1, "Match queued.", match.Number);
        }
        finally
        {
            _requestGate.Release();
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await store.EnsureCreatedAsync(stoppingToken);
        if (roster is not null)
            await roster.LoadAsync(stoppingToken);
        if (limits is not null)
            await limits.LoadAsync(stoppingToken);
        logger.LogInformation("Arena started: {Game}, {Mode}, schedule seed {Seed}.", settings.GameType,
            settings.IsOnDemand ? "matches on demand" : "continuous matches", _scheduleSeed);
        await BackfillBehaviorAsync(stoppingToken);

        var finished = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            CycleOutcome outcome;
            try
            {
                outcome = await RunCycleAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // Database unreachable, for instance. Nothing was lost: retry later.
                logger.LogError(ex, "Arena cycle failed.");
                outcome = CycleOutcome.Interrupted;
            }
            metrics?.GeneratorBeat(time.GetUtcNow());

            if (outcome is CycleOutcome.NothingRequested)
            {
                // Idle until a match is queued; the beat tells the health check the loop is alive.
                try
                {
                    await _wake.WaitAsync(TimeSpan.FromMinutes(1), stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                continue;
            }

            if (outcome is CycleOutcome.Completed or CycleOutcome.Aborted or CycleOutcome.Failed
                && ++finished >= settings.StopAfterMatches)
            {
                logger.LogInformation("{Count} matches finished: stopping as configured.", finished);
                lifetime?.StopApplication();
                break;
            }

            var delay = outcome switch
            {
                CycleOutcome.WaitingForBudget when settings.IsOnDemand => TimeSpan.Zero,
                CycleOutcome.WaitingForBudget or CycleOutcome.Interrupted => settings.IdlePollInterval,
                CycleOutcome.WaitingForBroadcast => TimeSpan.FromSeconds(5),
                _ => settings.DelayBetweenMatches,
            };
            try
            {
                await Task.Delay(delay, time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
        logger.LogInformation("Arena stopped. A match in progress will be resumed at the next start.");
    }

    /// <summary>One step of the loop: resume or play one match, or report why not.</summary>
    public async Task<CycleOutcome> RunCycleAsync(CancellationToken ct = default)
    {
        var status = await budget.GetStatusAsync(ct);

        if (await store.FindInterruptedAsync(ct) is { } interrupted)
        {
            if (interrupted.Resumes >= settings.MaxResumes)
            {
                await store.EndAsync(interrupted.Id, MatchStatus.Failed, $"Interrupted {interrupted.Resumes + 1} times, given up.", Now, ct);
                logger.LogError("Match #{Number} given up after {Resumes} resumes.", interrupted.Number, interrupted.Resumes);
                return CycleOutcome.Failed;
            }
            if (NeedsBudget(interrupted) && !status.CanAfford(CeilingOf(interrupted) - interrupted.CostUsd))
                return Wait(status);
            logger.LogWarning("Resuming match #{Number} after {Actions} saved decisions.", interrupted.Number, interrupted.ActionCount);
            return await PlayAsync(interrupted, resumed: true, ct);
        }

        if (settings.MaxBufferedMatches is { } buffer && await store.CountUnbroadcastAsync(ct) >= buffer)
            return CycleOutcome.WaitingForBroadcast;

        if (!settings.IsOnDemand)
            await TopUpQueueAsync(ct);
        var next = await store.NextScheduledAsync(ct);
        if (next is null)
        {
            if (settings.IsOnDemand)
                return CycleOutcome.NothingRequested;
            throw new InvalidOperationException("The queue is empty after being filled.");
        }
        if (NeedsBudget(next) && !status.CanAfford(CeilingOf(next)))
        {
            if (settings.IsOnDemand)
            {
                // A requested match must not start hours later, when the budget is back.
                await store.CancelScheduledAsync(next.Id, ct);
                logger.LogWarning("Match #{Number} removed from the queue: not enough budget left.", next.Number);
                return CycleOutcome.WaitingForBudget;
            }
            return Wait(status);
        }
        return await PlayAsync(next, resumed: false, ct);
    }

    private CycleOutcome Wait(BudgetStatus status)
    {
        logger.LogInformation("Budget left {Remaining:0.00} USD, below the {PerMatch:0.00} USD a match may cost: waiting.",
            status.Remaining, status.MaxPerMatch);
        return CycleOutcome.WaitingForBudget;
    }

    private static bool NeedsBudget(MatchEntity match) =>
        match.Seats.Any(s => !s.Model.Equals("random", StringComparison.OrdinalIgnoreCase));

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    /// <summary>Plans matches ahead so the upcoming lineup is known before it is played.</summary>
    /// <summary>
    /// Resumes a match stopped by its cost ceiling, from where it stopped, with a higher
    /// ceiling. Why it cannot, or null.
    /// </summary>
    public async Task<string?> ResumeStoppedAsync(Guid id, decimal maxCostUsd, CancellationToken ct = default)
    {
        if (maxCostUsd is <= 0 or > MaxCeilingUsd)
            return $"Plafond de coût : plus de 0 et au plus {MaxCeilingUsd} $.";
        if (await store.GetAsync(id, ct) is not { } match)
            return "Partie introuvable.";
        if (NeedsBudget(match) && !(await budget.GetStatusAsync(ct)).CanAfford(maxCostUsd - match.CostUsd))
            return $"Budget du jour ou du mois insuffisant pour {maxCostUsd - match.CostUsd:0.##} $ de plus.";
        if (await store.ReopenAbortedAsync(id, maxCostUsd, ct) is { } error)
            return error;
        logger.LogInformation("Match #{Number} reopened with a ceiling of {Ceiling} USD.", match.Number, maxCostUsd);
        _wake.Release();
        return null;
    }

    /// <summary>The first model of the match that does not answer, and why; null when all answer.</summary>
    private async Task<string?> UnavailableModelAsync(MatchPlan plan, CancellationToken ct)
    {
        if (probe is null)
            return null;
        var models = plan.Seats.Select(s => s.Model)
            .Where(m => !m.Equals("random", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var results = await Task.WhenAll(models.Select(async m => (Model: m, Error: await probe.CheckAsync(m, ct))));
        return results.FirstOrDefault(r => r.Error is not null) is { Error: { } error } failed
            ? $"Modèle indisponible : {failed.Model} ({error})."
            : null;
    }

    /// <summary>Most a match may cost: its own ceiling when the administrator set one.</summary>
    private decimal CeilingOf(MatchEntity match) => match.MaxCostUsd ?? settings.Budget.MaxPerMatchUsd;

    /// <summary>Why a set-up match cannot be played, or null. The engine itself checks the players and options.</summary>
    private string? CheckSetup(MatchPlan plan, MatchSetup setup)
    {
        if (setup.MaxCostUsd is { } ceiling && ceiling is <= 0 or > MaxCeilingUsd)
            return $"Plafond de coût : plus de 0 et au plus {MaxCeilingUsd} $.";
        if (setup.Language is { Length: > 0 } language && !AiArena.Core.Agents.Llm.AgentProfile.KnownLanguages.Contains(language.Trim().ToLowerInvariant()))
            return $"Langue inconnue : « {language} ».";
        if (setup.Seats is { } seats && (setup.Players is null || seats.Count != setup.Players))
            return "Choisissez le nombre de joueurs pour choisir les places.";
        foreach (var model in plan.Seats.Select(s => s.Model).Distinct())
        {
            if (model.Equals("random", StringComparison.OrdinalIgnoreCase))
                continue;
            // A chosen model must be in the roster (enabled or not): its key and price were checked there.
            if (roster is not null && !settings.Roster.Any(r => r.Model.Equals(model, StringComparison.OrdinalIgnoreCase)))
                return $"« {model} » n'est pas dans la liste des IA.";
            if (roster?.Validate([new RosterItem(model, 1, true)]) is { } error)
                return error;
        }
        try
        {
            registry.Get(plan.Configuration.GameType).Create(plan.Configuration);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or FormatException)
        {
            return e.Message;
        }
        return null;
    }

    public async Task TopUpQueueAsync(CancellationToken ct = default)
    {
        for (var queued = await store.CountAsync(MatchStatus.Scheduled, ct); queued < settings.QueueSize; queued++)
        {
            var number = await store.CountAsync(ct) + 1;
            var (plan, used) = await WithWishesAsync(generator.Create(_scheduleSeed, number), null, ct);
            var match = await store.ScheduleAsync(plan, Now, ct);
            await GrantAsync(used, match.Number);
        }
    }

    /// <summary>The plan with the spectators' next wishes in it, unless one of their models cannot play now.</summary>
    private async Task<(MatchPlan Plan, IReadOnlyList<ViewerWish> Used)> WithWishesAsync(MatchPlan plan, MatchSetup? setup, CancellationToken ct)
    {
        if (wishes is null)
            return (plan, []);
        var (wished, used) = wishes.Apply(plan, setup);
        if (used.Count == 0)
            return (plan, []);
        if (await UnavailableModelAsync(wished, ct) is { } unavailable)
        {
            logger.LogWarning("Spectators' wishes left for later: {Reason}", unavailable);
            return (plan, []);
        }
        return (wished, used);
    }

    private async Task GrantAsync(IReadOnlyList<ViewerWish> used, long number)
    {
        if (wishes is null || used.Count == 0)
            return;
        try
        {
            await wishes.GrantAsync(used, number);
            logger.LogInformation("Match #{Number} takes {Count} spectator wish(es).", number, used.Count);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Spectators' wishes of match #{Number} not granted.", number);
        }
    }

    private static string? ReplayError(IGameDefinition definition, GameConfiguration configuration, IReadOnlyList<RecordedAction> actions)
    {
        try
        {
            var engine = definition.Create(configuration);
            foreach (var recorded in actions)
                engine.Apply(recorded.Action);
            return null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return ex.Message;
        }
    }

    /// <summary>Behaviour indicators of a finished match, computed by code: the decisions' and the game's own.</summary>
    private IReadOnlyList<SeatMetric> Behavior(MatchRecord record) =>
        BehaviorMetrics.Of(record, games?.Find(record.Configuration.GameType));

    /// <summary>Version of the indicators' definitions for a game type: a seat stored with another one is computed again.</summary>
    private int BehaviorVersion(string gameType) => BehaviorMetrics.VersionOf(games?.Find(gameType));

    /// <summary>
    /// Computes the behaviour indicators of the matches that have none, or were computed with
    /// earlier definitions (their version changed since). Never stops the arena.
    /// </summary>
    public async Task BackfillBehaviorAsync(CancellationToken ct)
    {
        try
        {
            int filled;
            do
            {
                filled = await store.BackfillBehaviorAsync(BehaviorVersion, Behavior, 200, ct);
                if (filled > 0)
                    logger.LogInformation("Behaviour indicators computed (again) for {Count} earlier matches.", filled);
            }
            while (filled == 200);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Behaviour indicators of earlier matches could not be computed.");
        }
    }

    private async Task<CycleOutcome> PlayAsync(MatchEntity match, bool resumed, CancellationToken ct)
    {
        var plan = MatchStore.PlanOf(match);
        var definition = registry.Get(plan.Configuration.GameType);
        var engine = definition.Create(plan.Configuration);
        var agents = plan.Seats.Select((seat, index) => agentFactory.Create(seat, index, plan.Configuration)).ToList();
        var prior = resumed ? await store.LoadActionsAsync(match.Id, ct) : [];
        if (prior.Count > 0 && ReplayError(definition, plan.Configuration, prior) is { } replayError)
        {
            // The rules changed since the match started: it cannot continue where it stopped.
            await store.EndAsync(match.Id, MatchStatus.Failed, $"Saved actions no longer replay: {replayError}", Now, ct);
            logger.LogError("Match #{Number} cannot be resumed: {Error}", match.Number, replayError);
            return CycleOutcome.Failed;
        }

        // A model that does not answer would leave its seat silent all match: the match does not start.
        if (await UnavailableModelAsync(plan, ct) is { } unavailable)
        {
            // A match already under way keeps what it played: it can be resumed from the administration.
            await store.EndAsync(match.Id, prior.Count > 0 ? MatchStatus.Aborted : MatchStatus.Failed, unavailable, Now, ct);
            logger.LogError("Match #{Number} blocked: {Reason}", match.Number, unavailable);
            return prior.Count > 0 ? CycleOutcome.Aborted : CycleOutcome.Failed;
        }

        await store.MarkRunningAsync(match.Id, agents.Select(a => a.Descriptor).ToList(), Now, resumed, ct);

        var runner = new MatchRunner(new MatchRunnerOptions
        {
            DecisionTimeout = TimeSpan.FromSeconds(settings.DecisionTimeoutSeconds),
            MaxAttempts = settings.MaxAttempts,
            MaxCostUsd = CeilingOf(match),
            FloorArbiter = floorArbiter,
            FloorTimeout = TimeSpan.FromSeconds(settings.Veilleur.TimeoutSeconds),
        }, time);
        var hooks = new MatchRunHooks
        {
            MatchId = match.Id,
            PriorActions = prior,
            StartedAt = match.StartedAt is { } started ? DateTime.SpecifyKind(started, DateTimeKind.Utc) : null,
            // Not cancelled by shutdown: a batch that was paid for is always saved.
            OnProgress = async progress =>
            {
                await store.AppendAsync(match.Id, progress, CancellationToken.None);
                metrics?.GeneratorBeat(time.GetUtcNow());
                foreach (var lost in progress.NewActions.Where(a => a.Action.Kind == FloorActions.Unavailable))
                    logger.LogWarning("Match #{Number}: the debate goes on without the Veilleur: {Error}", match.Number, lost.Errors.FirstOrDefault());
            },
        };

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        lock (_currentLock)
            _current = (match.Id, stop);
        try
        {
            var record = await runner.RunAsync(engine, agents, hooks, stop.Token);
            var outcomes = Enumerable.Range(0, plan.Seats.Count).Select(seat =>
            {
                var state = engine.GetPrivateState(seat);
                return new SeatOutcome(state.GetValueOrDefault("role"), state.GetValueOrDefault("team"), record.Result.Winners.Contains(seat));
            }).ToList();
            var verified = MatchReplayer.Verify(definition, record);
            if (!verified)
                logger.LogError("Match #{Number} does not replay identically.", match.Number);

            await store.CompleteAsync(match.Id, record.Result, outcomes, verified, Now, CancellationToken.None, Behavior(record),
                BehaviorVersion(record.Configuration.GameType));
            if (metrics is not null)
            {
                metrics.MatchFinished("completed", record.EndedAt - record.StartedAt);
                foreach (var group in record.Actions.GroupBy(a => plan.Seats[a.Action.Actor].Model))
                    metrics.Decisions(group.Key, group.Count(), group.Count(a => a.IsFallback), group.Sum(a => a.Usage?.CostUsd ?? 0));
            }
            logger.LogInformation("Match #{Number} ({Kind}, {Players} players): {Outcome} after {Decisions} decisions, {Cost:0.0000} USD{Unpriced}.",
                match.Number, plan.Ranked ? "ranked" : "casual", plan.Seats.Count, record.Result.Outcome, record.Actions.Count,
                record.TotalUsage.CostUsd, record.TotalUsage.IsPriced ? "" : $" + {record.TotalUsage.UnpricedCalls} unpriced calls");
            return CycleOutcome.Completed;
        }
        catch (MatchBudgetExceededException ex)
        {
            await store.EndAsync(match.Id, MatchStatus.Aborted, ex.Message, Now, CancellationToken.None);
            metrics?.MatchFinished("aborted", TimeSpan.Zero);
            foreach (var group in ex.Actions.GroupBy(a => plan.Seats[a.Action.Actor].Model))
                metrics?.Decisions(group.Key, group.Count(), group.Count(a => a.IsFallback), group.Sum(a => a.Usage?.CostUsd ?? 0));
            logger.LogWarning("Match #{Number} aborted: {Message}", match.Number, ex.Message);
            return CycleOutcome.Aborted;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw; // Shutdown: the match stays running and is resumed at the next start.
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            await store.EndAsync(match.Id, MatchStatus.Aborted, "Stopped by an administrator.", Now, CancellationToken.None);
            metrics?.MatchFinished("aborted", TimeSpan.Zero);
            logger.LogWarning("Match #{Number} stopped by an administrator.", match.Number);
            return CycleOutcome.Aborted;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Match #{Number} interrupted; it will be resumed.", match.Number);
            metrics?.MatchFinished("interrupted", TimeSpan.Zero);
            return CycleOutcome.Interrupted;
        }
        finally
        {
            lock (_currentLock)
                _current = null;
        }
    }
}
