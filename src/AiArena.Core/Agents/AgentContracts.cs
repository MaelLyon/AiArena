using AiArena.Core.Games;

namespace AiArena.Core.Agents;

/// <summary>Who sits at a seat. Stored with the match for statistics and display.</summary>
public sealed record AgentDescriptor(
    string Name,
    string Provider,
    string Model,
    string? Personality = null,
    string? MemoryMode = null,
    string? Language = null);

/// <summary>Everything an agent may know when it decides. Never contains hidden information.</summary>
public sealed record DecisionContext(
    int Player,
    GameConfiguration Configuration,
    DecisionRequest Request,
    IReadOnlyDictionary<string, string> PrivateState,
    IReadOnlyList<GameEvent> VisibleEvents,
    string? PreviousError = null);

/// <summary>
/// An agent's answer: the move, plus what spectators and statistics need around it — the
/// private reasoning the model gave (never shown to other players) and what the call cost.
/// </summary>
public sealed record AgentDecision(GameAction Action, string? Thought = null, ModelUsage? Usage = null);

public interface IAgent
{
    AgentDescriptor Descriptor { get; }

    Task<AgentDecision> DecideAsync(DecisionContext context, CancellationToken cancellationToken);
}

/// <summary>
/// An agent failed to produce a usable answer (unparseable reply, refusal...). Carries the
/// usage already billed, so the cost of failed attempts is still counted.
/// </summary>
public sealed class AgentException(string message, ModelUsage? usage = null, Exception? inner = null)
    : Exception(message, inner)
{
    public ModelUsage? Usage { get; } = usage;
}
