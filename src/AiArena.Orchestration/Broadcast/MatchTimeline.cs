using AiArena.Core.Games;
using AiArena.Core.Matches;
using AiArena.Games;
using AiArena.Orchestration.Persistence;

namespace AiArena.Orchestration.Broadcast;

/// <param name="Role">Null in a live header, so the end is not spoiled; roles are in the events.</param>
public sealed record TimelineSeat(
    int Seat,
    string Name,
    string Model,
    string Personality,
    string Memory,
    string Language,
    string? Role,
    string? Team,
    bool? Won);

/// <summary>One decision of a player, with the private reasoning spectators may read.</summary>
public sealed record TimelineDecision(
    int Index,
    int Actor,
    string Kind,
    int? Target,
    string? Text,
    int? Amount,
    string? Thought,
    bool IsFallback,
    int Attempts,
    IReadOnlyList<string> Errors,
    decimal CostUsd);

/// <summary>Either an event or a decision, at its virtual time.</summary>
public sealed record TimelineItem(int Index, long TimeMs, GameEvent? Event = null, TimelineDecision? Decision = null);

/// <summary>
/// A match as spectators watch it: seats, then events and decisions in causal order. Each
/// decision sits right after the events its player had seen when deciding.
/// </summary>
public sealed record MatchTimeline(
    Guid MatchId,
    long Number,
    string GameType,
    bool Ranked,
    string? Outcome,
    string? Reason,
    IReadOnlyList<TimelineSeat> Seats,
    IReadOnlyList<TimelineItem> Items,
    long DurationMs,
    decimal CostUsd,
    DateTime? PlayedAt)
{
    /// <summary>The same timeline without items nor results, to announce a live match.</summary>
    public MatchTimeline Header() => this with
    {
        Outcome = null,
        Reason = null,
        Items = [],
        Seats = Seats.Select(s => s with { Role = null, Team = null, Won = null }).ToList(),
    };
}

public static class TimelineBuilder
{
    /// <summary>Replays the match to place every decision between the events around it.</summary>
    public static MatchTimeline Build(MatchEntity match, MatchRecord record, IGameDefinition definition) =>
        Build(match, record.Configuration, record.Actions, definition);

    /// <summary>
    /// The timeline of the decisions given. A match still being played gets a prefix of its
    /// final timeline: each decision only adds items after the ones already there.
    /// </summary>
    public static MatchTimeline Build(
        MatchEntity match, GameConfiguration configuration, IReadOnlyList<RecordedAction> actions, IGameDefinition definition)
    {
        var engine = definition.Create(configuration);
        var items = new List<TimelineItem>();
        var emitted = 0;
        var lastTime = 0L;

        void Flush()
        {
            for (; emitted < engine.Events.Count; emitted++)
            {
                var e = engine.Events[emitted];
                lastTime = Math.Max(lastTime, e.TimeMs);
                items.Add(new TimelineItem(items.Count, lastTime, Event: e));
            }
        }

        foreach (var recorded in actions)
        {
            Flush();
            var action = recorded.Action;
            if (AiArena.Core.Games.FloorActions.Contains(action.Kind))
            {
                // Not a player's decision: spectators only see who speaks.
                engine.Apply(action);
                continue;
            }
            lastTime = Math.Max(lastTime, engine.ClockMs);
            items.Add(new TimelineItem(items.Count, lastTime, Decision: new TimelineDecision(
                recorded.Index, action.Actor, action.Kind, action.Target, action.Text, action.Amount,
                recorded.Thought, recorded.IsFallback, recorded.Attempts, recorded.Errors, recorded.Usage?.CostUsd ?? 0)));
            engine.Apply(action);
        }
        Flush();

        var seats = match.Seats.OrderBy(s => s.Seat).Select(s => new TimelineSeat(
            s.Seat, GameCatalog.SeatName(match.GameType, s.Seat), s.Model, s.Personality, s.Memory, s.Language, s.Role, s.Team, s.Won)).ToList();

        // A match stopped by its cost ceiling has no outcome: its end screen says why it stopped.
        var reason = match.Status == MatchStatus.Aborted ? match.Error : match.Reason;
        return new MatchTimeline(match.Id, match.Number, match.GameType, match.Ranked, match.Outcome, reason,
            seats, items, lastTime, match.CostUsd, match.EndedAt);
    }
}
