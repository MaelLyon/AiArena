using AiArena.Core.Agents;
using AiArena.Core.Games;

namespace AiArena.Core.Matches;

/// <param name="Thought">Private reasoning the agent gave for this move: for spectators and replays only.</param>
/// <param name="Usage">Tokens and cost of every attempt for this decision, failed ones included.</param>
public sealed record RecordedAction(
    int Index,
    GameAction Action,
    int Attempts,
    bool IsFallback,
    IReadOnlyList<string> Errors,
    TimeSpan Duration,
    string? Thought = null,
    ModelUsage? Usage = null);

/// <summary>
/// Complete, self-sufficient record of a match: configuration, seats, every applied action
/// and every event. A match is generated once and can be broadcast many times from this.
/// </summary>
public sealed record MatchRecord(
    Guid MatchId,
    GameConfiguration Configuration,
    IReadOnlyList<AgentDescriptor> Seats,
    IReadOnlyList<RecordedAction> Actions,
    IReadOnlyList<GameEvent> Events,
    GameResult Result,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt)
{
    public ModelUsage TotalUsage => ModelUsage.Sum(Actions.Select(a => a.Usage));

    public ModelUsage UsageOf(int seat) => ModelUsage.Sum(Actions.Where(a => a.Action.Actor == seat).Select(a => a.Usage));
}

/// <summary>The match cost more than its budget. No further model call was made.</summary>
public sealed class MatchBudgetExceededException(decimal budgetUsd, ModelUsage spent, IReadOnlyList<RecordedAction> actions, IReadOnlyList<GameEvent> events)
    : Exception($"Match budget of {budgetUsd} USD exceeded: {spent.CostUsd:0.####} USD spent.")
{
    public decimal BudgetUsd { get; } = budgetUsd;
    public ModelUsage Spent { get; } = spent;
    public IReadOnlyList<RecordedAction> Actions { get; } = actions;
    public IReadOnlyList<GameEvent> Events { get; } = events;
}
