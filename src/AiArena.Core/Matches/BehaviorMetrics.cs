using AiArena.Core.Games;

namespace AiArena.Core.Matches;

/// <summary>
/// One behaviour indicator of one seat in one match: <see cref="Value"/> summed over
/// <see cref="Opportunities"/> occasions. A rate when Value counts occurrences (0 or 1 per
/// occasion), an average otherwise (tokens, milliseconds). Summing Value and Opportunities over
/// seats and matches, then dividing, gives the pooled rate or average of a model.
/// </summary>
public sealed record SeatMetric(int Seat, string Key, double Value, int Opportunities);

/// <summary>
/// Indicators every game has, read from the recorded decisions only. Each decision of a seat
/// is one occasion, whatever the game.
/// </summary>
public static class DecisionMetrics
{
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

    public static IReadOnlyList<string> Keys { get; } = [InvalidReply, Fallback, InputTokens, OutputTokens, LatencyMs];

    public static IReadOnlyList<SeatMetric> Of(MatchRecord record)
    {
        var metrics = new List<SeatMetric>();
        foreach (var seat in record.Actions.GroupBy(a => a.Action.Actor).OrderBy(g => g.Key))
        {
            var decisions = seat.Count();
            metrics.Add(new(seat.Key, InvalidReply, seat.Count(a => a.Errors.Count > 0 || a.IsFallback), decisions));
            metrics.Add(new(seat.Key, Fallback, seat.Count(a => a.IsFallback), decisions));
            metrics.Add(new(seat.Key, InputTokens,
                seat.Sum(a => (double)((a.Usage?.InputTokens ?? 0) + (a.Usage?.CacheReadTokens ?? 0) + (a.Usage?.CacheWriteTokens ?? 0))), decisions));
            metrics.Add(new(seat.Key, OutputTokens, seat.Sum(a => (double)(a.Usage?.OutputTokens ?? 0)), decisions));
            metrics.Add(new(seat.Key, LatencyMs, seat.Sum(a => a.Duration.TotalMilliseconds), decisions));
        }
        return metrics;
    }
}

/// <summary>
/// Behaviour indicators of a finished match, computed by code from its record: no model call,
/// no cost. The decisions' indicators come from <see cref="DecisionMetrics"/>, the game's own from
/// its module.
/// </summary>
public static class BehaviorMetrics
{
    public static IReadOnlyList<SeatMetric> Of(MatchRecord record, IGameModule? module)
    {
        var metrics = DecisionMetrics.Of(record).ToList();
        if (module is null)
            return metrics;
        try
        {
            metrics.AddRange(module.Behavior(record));
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            // A record the rules no longer replay (flagged by MatchReplayer.Verify): only the decisions' indicators.
        }
        return metrics;
    }
}
