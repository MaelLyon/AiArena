using AiArena.Core.Games;
using AiArena.Orchestration.Broadcast;

namespace AiArena.Orchestration.Tests;

public class TimelinePacerTests
{
    private static TimelineItem Event(int index, long timeMs, string type, string? text = null) =>
        new(index, timeMs, new GameEvent(index, 1, "day", type, EventVisibility.Public, [], Text: text, TimeMs: timeMs));

    private static MatchTimeline Timeline(params TimelineItem[] items) =>
        new(Guid.NewGuid(), 1, "test", false, null, null, [], items, 0, 0, null);

    // Speech moves and is read for one second per ten characters; everything else is fixed.
    private static TimeSpan? Reading(GameEvent e) => e.Type == "speech" ? TimeSpan.FromMilliseconds(100 * (e.Text?.Length ?? 0)) : null;

    [Fact]
    public void A_burst_of_messages_is_spread_between_the_fixed_moments_in_order()
    {
        var timeline = Timeline(
            Event(0, 0, "discussion_started"),
            Event(1, 1_000, "speech", new string('a', 30)),
            Event(2, 1_500, "speech", new string('b', 30)),
            Event(3, 2_000, "speech", new string('c', 30)),
            Event(4, 60_000, "discussion_ended"));

        var times = TimelinePacer.Pace(timeline, Reading).Items.Select(i => i.TimeMs).ToList();

        Assert.Equal(0, times[0]);
        Assert.Equal(60_000, times[4]);
        Assert.True(times.SequenceEqual(times.Order()));
        // Each message gets its reading time: no two in the same second any more.
        Assert.All(times.Zip(times.Skip(1)), pair => Assert.True(pair.Second - pair.First >= 5_000));
    }

    [Fact]
    public void Items_at_one_time_stay_together_and_after_the_last_fixed_moment_keep_their_time()
    {
        var timeline = Timeline(
            Event(0, 0, "discussion_started"),
            Event(1, 900, "speech", "hello"),
            new TimelineItem(2, 900),
            Event(3, 10_000, "discussion_ended"),
            Event(4, 11_000, "speech", "late"));

        var items = TimelinePacer.Pace(timeline, Reading).Items;

        Assert.Equal(items[1].TimeMs, items[2].TimeMs);
        Assert.NotEqual(900, items[1].TimeMs);
        Assert.Equal(11_000, items[4].TimeMs);
    }

    [Fact]
    public void Without_reading_times_nothing_moves()
    {
        var timeline = Timeline(Event(0, 0, "a"), Event(1, 700, "speech", "x"), Event(2, 9_000, "b"));
        Assert.Equal([0, 700, 9_000], TimelinePacer.Pace(timeline, _ => null).Items.Select(i => i.TimeMs));
    }
}
