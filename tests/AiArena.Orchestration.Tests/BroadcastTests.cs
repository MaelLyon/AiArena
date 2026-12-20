using AiArena.Core.Matches;
using AiArena.Orchestration;
using AiArena.Orchestration.Broadcast;
using AiArena.Orchestration.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace AiArena.Orchestration.Tests;

internal sealed class RecordingPublisher : IChannelPublisher
{
    public List<(MatchTimeline Header, bool IsReplay)> Started { get; } = [];
    public List<TimelineItem> Items { get; } = [];
    public List<MatchTimeline> Ended { get; } = [];
    public Action? OnItems { get; set; }

    public Task MatchStartedAsync(MatchTimeline header, bool isReplay, CancellationToken ct)
    {
        Started.Add((header, isReplay));
        return Task.CompletedTask;
    }

    public Task ItemsAsync(IReadOnlyList<TimelineItem> items, CancellationToken ct)
    {
        Items.AddRange(items);
        OnItems?.Invoke();
        return Task.CompletedTask;
    }

    public Task MatchEndedAsync(MatchTimeline result, CancellationToken ct)
    {
        Ended.Add(result);
        return Task.CompletedTask;
    }
}

public class BroadcastTests
{
    private static readonly BroadcastSettings Fast = new()
    {
        Speed = 1_000_000,
        MaxGap = TimeSpan.Zero,
        PauseBetweenMatches = TimeSpan.Zero,
    };

    private static ChannelBroadcaster Broadcaster(TestArena arena, RecordingPublisher publisher, ChannelState state, BroadcastSettings? settings = null) =>
        new(arena.Store, arena.Registry, state, publisher, settings ?? Fast, TimeProvider.System, NullLogger<ChannelBroadcaster>.Instance);

    private static async Task<MatchEntity> PlayOneAsync(TestArena arena)
    {
        Assert.Equal(CycleOutcome.Completed, await arena.Orchestrator().RunCycleAsync());
        return (await arena.Store.ListAsync(MatchStatus.Completed, 1, newestFirst: true))[0];
    }

    [Fact]
    public async Task Timeline_has_every_event_in_order_and_each_decision_after_what_its_player_had_seen()
    {
        using var arena = new TestArena();
        var match = await PlayOneAsync(arena);
        var record = (await arena.Store.LoadRecordAsync(match.Id))!;

        var timeline = TimelineBuilder.Build(match, record, arena.Registry.Get(match.GameType));

        Assert.Equal(record.Events.Select(e => e.Sequence), timeline.Items.Where(i => i.Event is not null).Select(i => i.Event!.Sequence));
        Assert.Equal(record.Actions.Select(a => a.Index), timeline.Items.Where(i => i.Decision is not null).Select(i => i.Decision!.Index));
        Assert.Equal(Enumerable.Range(0, timeline.Items.Count), timeline.Items.Select(i => i.Index));
        Assert.Equal(timeline.Items.Select(i => i.TimeMs).Order(), timeline.Items.Select(i => i.TimeMs));
        Assert.Equal(record.Events[^1].TimeMs, timeline.DurationMs);

        // Each decision comes after every event its player could see when deciding.
        var engine = arena.Registry.Get(match.GameType).Create(record.Configuration);
        foreach (var recorded in record.Actions)
        {
            var position = timeline.Items.First(i => i.Decision?.Index == recorded.Index).Index;
            var seenBefore = timeline.Items.Take(position).Count(i => i.Event is not null);
            Assert.Equal(engine.Events.Count, seenBefore);
            engine.Apply(recorded.Action);
        }

        Assert.All(timeline.Seats, s => Assert.NotNull(s.Role));
        var header = timeline.Header();
        Assert.Empty(header.Items);
        Assert.Null(header.Outcome);
        Assert.All(header.Seats, s => Assert.Null(s.Role ?? s.Team ?? (object?)s.Won));
    }

    [Fact]
    public async Task A_match_airs_while_it_is_played_and_waits_for_its_next_decisions()
    {
        using var arena = new TestArena();
        var played = await PlayOneAsync(arena);
        var full = TimelineBuilder.Build(played, (await arena.Store.LoadRecordAsync(played.Id))!, arena.Registry.Get(played.GameType));

        // Back to the middle of the game: half of the decisions are not made yet.
        List<ActionEntity> later;
        await using (var db = await arena.Contexts.CreateDbContextAsync())
        {
            var actions = await db.Actions.Where(a => a.MatchId == played.Id).OrderBy(a => a.Index).ToListAsync();
            later = actions.Skip(actions.Count / 2).ToList();
            db.Actions.RemoveRange(later);
            var match = await db.Matches.SingleAsync(m => m.Id == played.Id);
            match.Status = MatchStatus.Running;
            match.BroadcastCount = 0;
            await db.SaveChangesAsync();
        }
        var partial = TimelineBuilder.Build(played, (await arena.Store.LoadProgressAsync(played.Id))!.Value.Configuration,
            (await arena.Store.LoadProgressAsync(played.Id))!.Value.Actions, arena.Registry.Get(played.GameType));
        Assert.Equal(full.Items.Take(partial.Items.Count).Select(ArenaJson.Serialize), partial.Items.Select(ArenaJson.Serialize));

        var publisher = new RecordingPublisher();
        var settings = new BroadcastSettings
        {
            Speed = Fast.Speed, MaxGap = Fast.MaxGap, PauseBetweenMatches = Fast.PauseBetweenMatches,
            LiveDelay = TimeSpan.Zero, LivePollInterval = TimeSpan.FromMilliseconds(100),
        };
        var airing = Broadcaster(arena, publisher, new ChannelState(), settings).BroadcastNextAsync(CancellationToken.None);

        // The broadcast catches up with the players and waits.
        for (var i = 0; i < 200 && publisher.Items.Count < partial.Items.Count; i++)
            await Task.Delay(20);
        await Task.Delay(100);
        Assert.Equal(partial.Items.Count, publisher.Items.Count);
        Assert.False(airing.IsCompleted);

        // The players finish: the rest airs, then the result.
        // SQLite in tests: the broadcaster reading at the same moment can lock the file briefly.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using var db = await arena.Contexts.CreateDbContextAsync();
                db.Actions.AddRange(later.Select(a => new ActionEntity { MatchId = a.MatchId, Index = a.Index, Actor = a.Actor, Kind = a.Kind, IsFallback = a.IsFallback, Json = a.Json }));
                (await db.Matches.SingleAsync(m => m.Id == played.Id)).Status = MatchStatus.Completed;
                await db.SaveChangesAsync();
                break;
            }
            catch (Exception) when (attempt < 5)
            {
                await Task.Delay(50);
            }
        }
        Assert.True(await airing.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(full.Items.Select(ArenaJson.Serialize), publisher.Items.Select(ArenaJson.Serialize));
        Assert.False(publisher.Started.Single().IsReplay);
        Assert.NotNull(publisher.Ended.Single().Outcome);
    }

    [Fact]
    public async Task New_matches_air_first_in_order_then_old_ones_are_replayed()
    {
        using var arena = new TestArena();
        var first = await PlayOneAsync(arena);
        var second = await PlayOneAsync(arena);
        var publisher = new RecordingPublisher();
        var broadcaster = Broadcaster(arena, publisher, new ChannelState());

        Assert.True(await broadcaster.BroadcastNextAsync(CancellationToken.None));
        Assert.True(await broadcaster.BroadcastNextAsync(CancellationToken.None));
        Assert.True(await broadcaster.BroadcastNextAsync(CancellationToken.None));

        Assert.Equal([first.Id, second.Id, first.Id], publisher.Started.Select(s => s.Header.MatchId));
        Assert.Equal([false, false, true], publisher.Started.Select(s => s.IsReplay));
        Assert.All(publisher.Started, s => Assert.Null(s.Header.Outcome));
        Assert.All(publisher.Ended, e => Assert.NotNull(e.Outcome));
        Assert.Equal(2, (await arena.Store.GetAsync(first.Id))!.BroadcastCount);
        // Reruns in the channel's languages come first; any other one when there is none.
        Assert.Equal(second.Id, (await arena.Store.NextToBroadcastAsync(true, CancellationToken.None, ["en"]))!.Id);
        await using (var db = await arena.Contexts.CreateDbContextAsync())
        {
            foreach (var seat in db.Seats.Where(s => s.MatchId == first.Id))
                seat.Language = "en";
            await db.SaveChangesAsync();
        }
        Assert.Equal(first.Id, (await arena.Store.NextToBroadcastAsync(true, CancellationToken.None, ["en"]))!.Id);

        var events = publisher.Items.Where(i => i.Event is not null).Select(i => i.Event!).ToList();
        Assert.Equal(first.EventCount + second.EventCount + first.EventCount, events.Count);
    }

    [Fact]
    public async Task A_skipped_match_ends_at_once_with_its_result_and_a_short_pause()
    {
        using var arena = new TestArena();
        var match = await PlayOneAsync(arena);
        var publisher = new RecordingPublisher();
        var state = new ChannelState();
        // Real pace: the match alone would take minutes, the normal pause one more.
        var slow = new BroadcastSettings { Speed = 1, MaxGap = TimeSpan.FromSeconds(1), PauseBetweenMatches = TimeSpan.FromMinutes(1) };
        var broadcaster = Broadcaster(arena, publisher, state, slow);
        Assert.False(broadcaster.Skip());
        publisher.OnItems = () => broadcaster.Skip();

        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.True(await broadcaster.BroadcastNextAsync(CancellationToken.None));

        Assert.True(watch.Elapsed < ChannelBroadcaster.PauseAfterSkip + TimeSpan.FromSeconds(3));
        Assert.True(publisher.Items.Count < match.EventCount);
        Assert.NotNull(Assert.Single(publisher.Ended).Outcome);
        Assert.Equal(ChannelStatus.Intermission, state.Snapshot().Status);
    }

    [Fact]
    public async Task Nothing_airs_without_completed_matches_or_when_replays_are_off()
    {
        using var arena = new TestArena();
        var publisher = new RecordingPublisher();
        Assert.False(await Broadcaster(arena, publisher, new ChannelState()).BroadcastNextAsync(CancellationToken.None));

        await PlayOneAsync(arena);
        var noReplays = new BroadcastSettings { Speed = Fast.Speed, MaxGap = TimeSpan.Zero, PauseBetweenMatches = TimeSpan.Zero, ReplayWhenIdle = false };
        var broadcaster = Broadcaster(arena, publisher, new ChannelState(), noReplays);
        Assert.True(await broadcaster.BroadcastNextAsync(CancellationToken.None));
        Assert.False(await broadcaster.BroadcastNextAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_spectator_joining_mid_match_gets_what_was_shown_without_spoilers()
    {
        using var arena = new TestArena();
        await PlayOneAsync(arena);
        var state = new ChannelState();
        var publisher = new RecordingPublisher();
        ChannelSnapshot? midway = null;
        publisher.OnItems = () => midway ??= publisher.Items.Count > 20 ? state.Snapshot() : null;

        await Broadcaster(arena, publisher, state).BroadcastNextAsync(CancellationToken.None);

        Assert.NotNull(midway);
        Assert.Equal(ChannelStatus.Live, midway.Status);
        Assert.Equal(publisher.Items.Take(midway.Items.Count).Select(i => i.Index), midway.Items.Select(i => i.Index));
        Assert.Null(midway.Match!.Outcome);
        Assert.All(midway.Match.Seats, s => Assert.Null(s.Role));

        var after = state.Snapshot();
        Assert.Equal(ChannelStatus.Intermission, after.Status);
        Assert.NotNull(after.Match!.Outcome);
    }

    [Fact]
    public async Task Generation_waits_while_enough_matches_wait_for_the_channel()
    {
        var settings = TestArena.Defaults();
        settings.MaxBufferedMatches = 2;
        using var arena = new TestArena(settings);
        var orchestrator = arena.Orchestrator();

        Assert.Equal(CycleOutcome.Completed, await orchestrator.RunCycleAsync());
        Assert.Equal(CycleOutcome.Completed, await orchestrator.RunCycleAsync());
        Assert.Equal(CycleOutcome.WaitingForBroadcast, await orchestrator.RunCycleAsync());

        await Broadcaster(arena, new RecordingPublisher(), new ChannelState()).BroadcastNextAsync(CancellationToken.None);
        Assert.Equal(CycleOutcome.Completed, await orchestrator.RunCycleAsync());
    }
}
