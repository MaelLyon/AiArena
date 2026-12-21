using AiArena.Games;
using AiArena.Orchestration.Betting;
using AiArena.Orchestration.Persistence;
using AiArena.Orchestration.Twitch;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AiArena.Orchestration.Tests;

public class LiveSlotsTests
{
    private static ArenaSettings OnDemand()
    {
        var settings = TestArena.Defaults();
        settings.StartMode = "on-demand";
        settings.Languages = ["fr"];
        return settings;
    }

    private static LiveSlots Slots(FakeTimeProvider clock, ArenaSettings arena, ArenaOrchestrator? orchestrator = null, params string[] times) =>
        new(new LiveSlotSettings { Times = [.. times], TimeZone = "Europe/Paris", Matches = 2 }, arena, clock, NullLogger<LiveSlots>.Instance, orchestrator);

    [Fact]
    public void The_next_slot_is_read_in_its_time_zone()
    {
        // 18:30 in Paris (winter: UTC+1).
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 21, 17, 30, 0, TimeSpan.Zero));
        var slots = Slots(clock, OnDemand(), null, "21:00", "14:00", "bad");

        var next = slots.Next()!;
        Assert.Equal(new DateTimeOffset(2026, 12, 21, 20, 0, 0, TimeSpan.Zero), next.Start.ToUniversalTime());
        Assert.False(next.OnNow);
        Assert.Equal("Soirée des IA : parties neuves en direct", next.Title);
        Assert.Equal(14, slots.Week().Count);

        // During the slot: it is on now.
        clock.Advance(TimeSpan.FromHours(3));
        Assert.True(slots.Next()!.OnNow);
        // After it: tomorrow's first one.
        clock.Advance(TimeSpan.FromHours(2));
        Assert.Equal(new DateTimeOffset(2026, 12, 22, 13, 0, 0, TimeSpan.Zero), slots.Next()!.Start.ToUniversalTime());
    }

    [Fact]
    public void No_slot_without_times_or_in_continuous_mode()
    {
        var clock = new FakeTimeProvider();
        Assert.Null(Slots(clock, OnDemand()).Next());
        Assert.Null(Slots(clock, TestArena.Defaults(), null, "21:00").Next());
    }

    [Fact]
    public async Task A_slot_requests_its_new_matches()
    {
        var settings = OnDemand();
        using var arena = new TestArena(settings);
        var orchestrator = arena.Orchestrator();
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var slots = Slots(clock, settings, orchestrator, "21:00");

        Assert.Equal(2, await slots.ServeAsync(clock.GetUtcNow(), default));
        Assert.Equal(2, await arena.Store.CountAsync(MatchStatus.Scheduled));
    }

    [Fact]
    public async Task The_slots_go_on_the_twitch_schedule_once_each_weekday()
    {
        using var arena = new TestArena();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 21, 17, 30, 0, TimeSpan.Zero));
        var fake = new FakeTwitch();
        var http = new HttpClient(fake);
        var twitch = new TwitchSettings { ClientId = "id", ClientSecret = "s" };
        var connection = new TwitchConnection(twitch, arena.Contexts, arena.Store, http, clock);
        await connection.SaveAsync("refresh");
        var slotSettings = new LiveSlotSettings { Times = ["21:00"] };
        var slots = new LiveSlots(slotSettings, OnDemand(), clock, NullLogger<LiveSlots>.Instance);
        var schedule = new TwitchSchedule(new TwitchApi(http, twitch, connection, clock, NullLogger<TwitchApi>.Instance), slots, slotSettings, clock,
            NullLogger<TwitchSchedule>.Instance);

        await schedule.SyncAsync(default);

        Assert.Equal(7, fake.Calls.Count(c => c == "POST /helix/schedule/segment"));
        Assert.DoesNotContain("DELETE /helix/schedule/segment", fake.Calls);
    }
}
