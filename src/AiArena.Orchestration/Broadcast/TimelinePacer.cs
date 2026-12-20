using AiArena.Core.Games;

namespace AiArena.Orchestration.Broadcast;

/// <summary>
/// Spreads the messages of a timeline for spectators. The players' answers come in bursts
/// (several in one second, then a long silence while the models think): between two fixed
/// moments of the game (a phase change, a vote...), the moments the game lets move are spread
/// so that each stays on screen for its reading time, in their order. The fixed moments keep
/// their time, so the game's clocks stay right. Presentation only: the record is unchanged.
/// </summary>
public static class TimelinePacer
{
    /// <summary>Time left after a fixed moment before the first message that follows it.</summary>
    private static readonly TimeSpan AfterFixed = TimeSpan.FromSeconds(1.5);

    /// <summary>Least time between two moments that move, so none is lost in the other.</summary>
    private static readonly TimeSpan Least = TimeSpan.FromMilliseconds(300);

    /// <param name="readingTime">
    /// How long an event stays on screen when it may move, or null for a fixed moment. A group of
    /// items at one time moves only when all its events may move; decisions follow their events.
    /// </param>
    public static MatchTimeline Pace(MatchTimeline timeline, Func<GameEvent, TimeSpan?> readingTime)
    {
        var items = timeline.Items;
        if (items.Count == 0)
            return timeline;

        // Items at one time air together: they are paced as one group.
        var groups = new List<(int Start, int End, long TimeMs, TimeSpan? Reading)>();
        for (var start = 0; start < items.Count;)
        {
            var end = start;
            while (end < items.Count && items[end].TimeMs == items[start].TimeMs)
                end++;
            TimeSpan? reading = TimeSpan.Zero;
            for (var i = start; i < end && reading is not null; i++)
                if (items[i].Event is { } e)
                    reading = readingTime(e) is { } r ? reading + r : null;
            groups.Add((start, end, items[start].TimeMs, reading));
            start = end;
        }

        var times = groups.Select(g => g.TimeMs).ToArray();
        var anchor = -1;
        for (var g = 0; g < groups.Count; g++)
        {
            if (groups[g].Reading is not null)
                continue;
            if (anchor >= 0 && g - anchor > 1)
                Spread(groups, times, anchor, g);
            anchor = g;
        }
        // The moments after the last fixed one keep their time: what closes them is not known yet.

        var paced = new List<TimelineItem>(items.Count);
        for (var g = 0; g < groups.Count; g++)
            for (var i = groups[g].Start; i < groups[g].End; i++)
                paced.Add(items[i] with { TimeMs = times[g] });
        return timeline with { Items = paced };
    }

    /// <summary>Spreads the groups strictly between two fixed ones over the time between them.</summary>
    private static void Spread(List<(int Start, int End, long TimeMs, TimeSpan? Reading)> groups, long[] times, int from, int to)
    {
        var span = groups[to].TimeMs - groups[from].TimeMs;
        // Gap before each moving group: the reading time of what was shown just before it.
        var gaps = new List<double> { AfterFixed.TotalMilliseconds };
        for (var g = from + 1; g < to; g++)
            gaps.Add(Math.Max(Least.TotalMilliseconds, groups[g].Reading!.Value.TotalMilliseconds));
        var total = gaps.Sum();
        var at = 0.0;
        for (var g = from + 1; g < to; g++)
        {
            at += gaps[g - from - 1];
            times[g] = groups[from].TimeMs + (long)Math.Round(span * at / total);
        }
    }
}
