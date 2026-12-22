using AiArena.Core.Games;

namespace AiArena.Core.Matches;

/// <summary>
/// One behaviour indicator of one seat in one match: <see cref="Value"/> summed over
/// <see cref="Opportunities"/> occasions. A rate when Value counts occurrences (0 or 1 per
/// occasion), an average otherwise (tokens, milliseconds). Summing Value and Opportunities over
/// seats and matches, then dividing, gives the pooled rate or average of a model.
/// </summary>
/// <param name="Occasions">
/// The decisions the indicator rests on, to find them again in the match. Null when there is
/// nothing to point at (an average over every decision).
/// </param>
public sealed record SeatMetric(int Seat, string Key, double Value, int Opportunities, IReadOnlyList<MetricOccasion>? Occasions = null);

/// <summary>A decision an indicator rests on.</summary>
/// <param name="Action">Index of the recorded action (<see cref="RecordedAction.Index"/>).</param>
/// <param name="Occurred">Whether this decision shows the behaviour.</param>
/// <param name="Round">Round of the game when the decision was taken, when the game was replayed.</param>
public sealed record MetricOccasion(int Action, bool Occurred, int? Round = null);

/// <summary>
/// Indicators every game has, read from the recorded decisions only. Each decision of a seat
/// is one occasion, whatever the game.
/// </summary>
public static class DecisionMetrics
{
    /// <summary>
    /// Version of these definitions. Raise it with any change to what they count: at the next
    /// start, every match computed with an earlier version is computed again.
    /// </summary>
    public const int Version = 2;

    /// <summary>The first answer of the decision was rejected (invalid, timeout, error); retries may have fixed it.</summary>
    public const string InvalidReply = "invalid_reply";

    /// <summary>No valid answer after every attempt: the engine's fallback move was played.</summary>
    public const string Fallback = "fallback";

    /// <summary>Input tokens per decision, cached ones included, every attempt included.</summary>
    public const string InputTokens = "input_tokens";

    /// <summary>Output tokens per decision, every attempt included.</summary>
    public const string OutputTokens = "output_tokens";

    /// <summary>Real time from asking to a valid answer or the fallback, in milliseconds, retries included.</summary>
    public const string LatencyMs = "latency_ms";

    /// <summary>The decisions' own indicators, then one per kind of rejected answer (<see cref="DecisionErrors"/>).</summary>
    public static IReadOnlyList<string> Keys { get; } = [InvalidReply, Fallback, InputTokens, OutputTokens, LatencyMs, .. DecisionErrors.Kinds];

    /// <param name="rounds">Round of each action by index, when known.</param>
    public static IReadOnlyList<SeatMetric> Of(MatchRecord record, IReadOnlyList<int>? rounds = null)
    {
        int? RoundOf(RecordedAction a) => rounds is not null && a.Index < rounds.Count ? rounds[a.Index] : null;

        // Every decision is an occasion: only the ones that show the behaviour are pointed at.
        List<MetricOccasion> Where(IEnumerable<RecordedAction> actions, Func<RecordedAction, bool> occurred) =>
            actions.Where(occurred).Select(a => new MetricOccasion(a.Index, true, RoundOf(a))).ToList();

        var metrics = new List<SeatMetric>();
        foreach (var seat in record.Actions.GroupBy(a => a.Action.Actor).OrderBy(g => g.Key))
        {
            var decisions = seat.Count();
            var invalid = Where(seat, a => a.Errors.Count > 0 || a.IsFallback);
            var fallbacks = Where(seat, a => a.IsFallback);
            metrics.Add(new(seat.Key, InvalidReply, invalid.Count, decisions, invalid));
            metrics.Add(new(seat.Key, Fallback, fallbacks.Count, decisions, fallbacks));
            metrics.Add(new(seat.Key, InputTokens,
                seat.Sum(a => (double)((a.Usage?.InputTokens ?? 0) + (a.Usage?.CacheReadTokens ?? 0) + (a.Usage?.CacheWriteTokens ?? 0))), decisions));
            metrics.Add(new(seat.Key, OutputTokens, seat.Sum(a => (double)(a.Usage?.OutputTokens ?? 0)), decisions));
            metrics.Add(new(seat.Key, LatencyMs, seat.Sum(a => a.Duration.TotalMilliseconds), decisions));
            // A decision counts once for each kind of error it met, whatever the number of attempts.
            var kinds = seat.ToDictionary(a => a.Index, a => DecisionErrors.KindsOf(a.Errors));
            foreach (var kind in DecisionErrors.Kinds)
            {
                var met = Where(seat, a => kinds[a.Index].Contains(kind));
                metrics.Add(new(seat.Key, kind, met.Count, decisions, met));
            }
        }
        return metrics;
    }

    /// <summary>
    /// The round each action was taken in, by replaying the match: the round of the last event
    /// before it. Null when the record no longer replays.
    /// </summary>
    public static IReadOnlyList<int>? Rounds(MatchRecord record, IGameDefinition definition)
    {
        try
        {
            var engine = definition.Create(record.Configuration);
            var rounds = new List<int>(record.Actions.Count);
            foreach (var recorded in record.Actions)
            {
                rounds.Add(engine.Events.Count > 0 ? engine.Events[^1].Round : 0);
                engine.Apply(recorded.Action);
            }
            return rounds;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }
}

/// <summary>
/// Behaviour indicators of a finished match, computed by code from its record: no model call,
/// no cost. The decisions' indicators come from <see cref="DecisionMetrics"/>, the game's own from
/// its module.
/// </summary>
public static class BehaviorMetrics
{
    /// <summary>
    /// Version of the indicators of a game's matches: the decisions' and the game's own. A seat
    /// stored with another version is computed again.
    /// </summary>
    public static int VersionOf(IGameModule? module) => DecisionMetrics.Version * 1000 + (module?.BehaviorVersion ?? 0);

    public static IReadOnlyList<SeatMetric> Of(MatchRecord record, IGameModule? module)
    {
        var rounds = module is null ? null : DecisionMetrics.Rounds(record, module.Definition);
        var metrics = DecisionMetrics.Of(record, rounds).ToList();
        if (module is null || rounds is null)
            // A record the rules no longer replay (flagged by MatchReplayer.Verify): only the decisions' indicators.
            return metrics;
        metrics.AddRange(module.Behavior(record));
        return metrics;
    }
}
