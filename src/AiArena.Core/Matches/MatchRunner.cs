using System.Diagnostics;
using AiArena.Core.Agents;
using AiArena.Core.Agents.Llm;
using AiArena.Core.Games;

namespace AiArena.Core.Matches;

public sealed record MatchRunnerOptions
{
    public TimeSpan DecisionTimeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>Attempts per decision before the engine's fallback action is used.</summary>
    public int MaxAttempts { get; init; } = 3;

    /// <summary>Answers the engine's <see cref="FloorRequest"/>s; without one, the game goes on by itself.</summary>
    public IFloorArbiter? FloorArbiter { get; init; }

    public TimeSpan FloorTimeout { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>Hard stop against engines that never end.</summary>
    public int MaxDecisions { get; init; } = 20_000;

    /// <summary>
    /// Cost ceiling of one match in USD. Checked before each batch of model calls, so a match
    /// may overshoot by at most one batch. Unpriced models count as free here.
    /// </summary>
    public decimal? MaxCostUsd { get; init; }
}

public sealed record MatchRunHooks
{
    public Guid MatchId { get; init; } = Guid.NewGuid();

    /// <summary>Actions already played, to resume an interrupted match. Indexes must be 0..n-1.</summary>
    public IReadOnlyList<RecordedAction> PriorActions { get; init; } = [];

    /// <summary>Start time to keep when resuming.</summary>
    public DateTimeOffset? StartedAt { get; init; }

    /// <summary>Called for every new event, in order, e.g. to broadcast live.</summary>
    public Func<GameEvent, Task>? OnEvent { get; init; }

    /// <summary>
    /// Called once with the opening events, then after every batch of decisions with the new
    /// actions and events, before the next model call: the place to save progress, so a crash
    /// loses at most the batch in flight.
    /// </summary>
    public Func<MatchProgress, Task>? OnProgress { get; init; }
}

/// <param name="Spent">Total usage of the match so far, prior actions included.</param>
public sealed record MatchProgress(IReadOnlyList<RecordedAction> NewActions, IReadOnlyList<GameEvent> NewEvents, ModelUsage Spent);

/// <summary>
/// Drives one game: asks agents for the pending decisions, validates their answers, retries
/// a bounded number of times, falls back to a safe action, and records everything.
/// </summary>
public sealed class MatchRunner(MatchRunnerOptions? options = null, TimeProvider? timeProvider = null)
{
    private readonly MatchRunnerOptions _options = options ?? new MatchRunnerOptions();
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    /// <param name="onEvent">Called for every new event, in order, e.g. to broadcast live.</param>
    public Task<MatchRecord> RunAsync(
        IGameEngine engine,
        IReadOnlyList<IAgent> agents,
        Func<GameEvent, Task>? onEvent = null,
        CancellationToken cancellationToken = default) =>
        RunAsync(engine, agents, new MatchRunHooks { OnEvent = onEvent }, cancellationToken);

    /// <summary>
    /// Runs a new match, or resumes one from <see cref="MatchRunHooks.PriorActions"/>: those are
    /// applied to the fresh engine first (the game is deterministic, so this rebuilds the exact
    /// state), their events are not published again, and their cost counts against the budget.
    /// </summary>
    public async Task<MatchRecord> RunAsync(
        IGameEngine engine,
        IReadOnlyList<IAgent> agents,
        MatchRunHooks hooks,
        CancellationToken cancellationToken = default)
    {
        if (agents.Count != engine.Configuration.PlayerCount)
            throw new ArgumentException(
                $"Expected {engine.Configuration.PlayerCount} agents, got {agents.Count}.", nameof(agents));

        var startedAt = hooks.StartedAt ?? _time.GetUtcNow();
        var actions = new List<RecordedAction>();
        foreach (var prior in hooks.PriorActions)
        {
            if (prior.Index != actions.Count)
                throw new ArgumentException($"Prior action {actions.Count} is missing or out of order.", nameof(hooks));
            engine.Apply(prior.Action);
            actions.Add(prior);
        }
        var spent = ModelUsage.Sum(actions.Select(a => a.Usage));
        var published = actions.Count == 0 ? 0 : engine.Events.Count;

        if (actions.Count == 0)
        {
            published = await PublishAsync(engine, published, hooks.OnEvent);
            await ReportAsync(hooks, [], engine.Events, spent);
        }

        while (!engine.IsOver)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var pending = engine.PendingDecisions.ToList();
            if (pending.Count == 0)
                throw new InvalidOperationException("The engine is not over but expects no decision.");
            if (actions.Count + pending.Count > _options.MaxDecisions)
                throw new InvalidOperationException($"Match exceeded {_options.MaxDecisions} decisions.");
            if (_options.MaxCostUsd is { } budget && spent.CostUsd >= budget)
                throw new MatchBudgetExceededException(budget, spent, actions, engine.Events.ToList());

            // Simultaneous decisions all see the same state: every context is built before any apply.
            var decisions = await Task.WhenAll(
                pending.Select(request => request.Floor is { } floor
                    ? GiveFloorAsync(engine, agents, request, floor with { Match = hooks.MatchId }, cancellationToken)
                    : DecideAsync(engine, agents[request.Player], request, cancellationToken)));

            var firstNew = actions.Count;
            var firstNewEvent = published;
            foreach (var decision in decisions)
            {
                engine.Apply(decision.Action);
                actions.Add(decision with { Index = actions.Count });
                spent = spent.Add(decision.Usage);
            }

            published = await PublishAsync(engine, published, hooks.OnEvent);
            await ReportAsync(hooks, actions.Skip(firstNew).ToList(), engine.Events.Skip(firstNewEvent).ToList(), spent);
        }

        return new MatchRecord(
            hooks.MatchId,
            engine.Configuration,
            agents.Select(a => a.Descriptor).ToList(),
            actions,
            engine.Events.ToList(),
            engine.Result!,
            startedAt,
            _time.GetUtcNow());
    }

    /// <summary>Asks the arbiter who wants to speak. Not a player's failure when it does not answer, so never marked as a fallback.</summary>
    private async Task<RecordedAction> GiveFloorAsync(
        IGameEngine engine, IReadOnlyList<IAgent> agents, DecisionRequest request, FloorRequest floor, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var error = "No arbiter is configured.";
        if (_options.FloorArbiter is { } arbiter)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_options.FloorTimeout);
            try
            {
                var candidates = floor.Candidates
                    .Select(c => c with { Sensitivity = Personalities.Sensitivity(agents[c.Player].Descriptor.Personality) }).ToList();
                var urges = await arbiter.ScoreAsync(floor with { Candidates = candidates }, timeout.Token).WaitAsync(timeout.Token);
                return new RecordedAction(0, new GameAction(request.Player, FloorActions.Urges, Urges: urges), 1, false, [], stopwatch.Elapsed);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                error = $"No answer from the arbiter after {_options.FloorTimeout.TotalSeconds:0.#}s.";
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                error = $"Arbiter error: {ex.GetType().Name}: {ex.Message}";
            }
        }
        return new RecordedAction(0, engine.CreateFallbackAction(request), 1, false, [error], stopwatch.Elapsed);
    }

    private async Task<RecordedAction> DecideAsync(
        IGameEngine engine, IAgent agent, DecisionRequest request, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var errors = new List<string>();
        ModelUsage? usage = null;
        var baseContext = new DecisionContext(
            request.Player,
            engine.Configuration,
            request,
            engine.GetPrivateState(request.Player),
            engine.EventsVisibleTo(request.Player).ToList());

        for (var attempt = 1; attempt <= _options.MaxAttempts; attempt++)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_options.DecisionTimeout);
            try
            {
                var context = baseContext with { PreviousError = errors.LastOrDefault() };
                var decision = await agent.DecideAsync(context, timeout.Token).WaitAsync(timeout.Token);
                usage = Add(usage, decision?.Usage);
                var validation = ValidateFor(engine, request, decision?.Action);
                if (validation.IsValid)
                    return new RecordedAction(0, decision!.Action, attempt, false, errors, stopwatch.Elapsed, decision.Thought, usage);
                errors.Add(validation.Error!);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                errors.Add($"Timeout after {_options.DecisionTimeout.TotalSeconds:0.#}s.");
            }
            catch (AgentException ex)
            {
                usage = Add(usage, ex.Usage);
                errors.Add($"Invalid reply: {ex.Message}");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                errors.Add($"Agent error: {ex.GetType().Name}: {ex.Message}");
            }
        }

        return new RecordedAction(0, engine.CreateFallbackAction(request), _options.MaxAttempts, true, errors, stopwatch.Elapsed, null, usage);
    }

    private static ModelUsage? Add(ModelUsage? total, ModelUsage? usage) =>
        usage is null ? total : (total ?? ModelUsage.None).Add(usage);

    private static ValidationResult ValidateFor(IGameEngine engine, DecisionRequest request, GameAction? action)
    {
        if (action is null)
            return ValidationResult.Fail("No action returned.");
        var check = request.Check(action);
        return check.IsValid ? engine.Validate(action) : check;
    }

    private static Task ReportAsync(MatchRunHooks hooks, IReadOnlyList<RecordedAction> actions, IReadOnlyList<GameEvent> events, ModelUsage spent) =>
        hooks.OnProgress is null ? Task.CompletedTask : hooks.OnProgress(new MatchProgress(actions, events.ToList(), spent));

    private static async Task<int> PublishAsync(IGameEngine engine, int published, Func<GameEvent, Task>? onEvent)
    {
        var events = engine.Events;
        if (onEvent is not null)
            for (var i = published; i < events.Count; i++)
                await onEvent(events[i]);
        return events.Count;
    }
}
