using System.Text.Json.Nodes;
using AiArena.Core.Games;
using AiArena.Core.Matches;
using AiArena.Games;
using AiArena.Orchestration.Betting;
using AiArena.Orchestration.Broadcast;
using AiArena.Orchestration.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AiArena.Orchestration.Tests;

/// <summary>A platform that also reports who bet what.</summary>
internal sealed class ReportingBettingPlatform : IBettingPlatform
{
    private readonly FakeBettingPlatform _inner = new();

    public List<BetPredictor> Predictors { get; } = [];
    public FakeBettingPlatform Inner => _inner;

    public string Name => "Fake";
    public bool IsConfigured => true;

    public Task<OpenBet> OpenAsync(BetProposal proposal, TimeSpan window, CancellationToken ct) => _inner.OpenAsync(proposal, window, ct);
    public Task ResolveAsync(OpenBet bet, string outcomeId, CancellationToken ct) => _inner.ResolveAsync(bet, outcomeId, ct);
    public Task CancelAsync(OpenBet bet, CancellationToken ct) => _inner.CancelAsync(bet, ct);

    public Task<IReadOnlyList<BetPredictor>> PredictorsAsync(OpenBet bet, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<BetPredictor>>(Predictors.ToList());
}

public class BettorsTests
{
    private static readonly GameConfiguration Werewolf = new("werewolf", 8, 1, new Dictionary<string, string>());

    private static MatchOnAir OnAir(bool isReplay = false, TimeSpan? duration = null) =>
        new(Guid.NewGuid(), 7, "werewolf", Werewolf, "fr", isReplay, duration);

    [Fact]
    public async Task A_rerun_cut_before_its_bet_opened_on_the_video_opens_none()
    {
        var platform = new FakeBettingPlatform();
        var clock = new FakeTimeProvider();
        var betting = new BettingService(GameCatalog.Modules, platform,
            new BettingSettings { Enabled = true, OnReplays = true, VideoDelay = TimeSpan.FromSeconds(30) }, clock,
            NullLogger<BettingService>.Instance);
        var cut = OnAir(isReplay: true);
        var next = OnAir();

        await betting.OnAirAsync(cut, default);
        await betting.OffAirAsync(cut, null, default);
        await betting.OnAirAsync(next, default);
        clock.Advance(TimeSpan.FromSeconds(30));
        await betting.Idle;

        // Only the new match gets a prediction: Twitch runs one at a time.
        Assert.Single(platform.Opened);
        Assert.Empty(platform.Canceled);
    }

    [Fact]
    public async Task A_rerun_cut_after_its_bet_opened_refunds_it()
    {
        var platform = new FakeBettingPlatform();
        var betting = new BettingService(GameCatalog.Modules, platform,
            new BettingSettings { Enabled = true, OnReplays = true, VideoDelay = TimeSpan.Zero }, TimeProvider.System,
            NullLogger<BettingService>.Instance);
        var cut = OnAir(isReplay: true);

        await betting.OnAirAsync(cut, default);
        await betting.OffAirAsync(cut, null, default);

        Assert.Equal(["bet1"], platform.Canceled);
        Assert.Equal(BetState.Refunded, Assert.Single(betting.Status().Recent).State);
    }

    [Fact]
    public void The_window_shrinks_on_a_short_match_but_never_under_what_Twitch_accepts()
    {
        var betting = new BettingService(GameCatalog.Modules, new FakeBettingPlatform(),
            new BettingSettings { Window = TimeSpan.FromSeconds(90) }, TimeProvider.System, NullLogger<BettingService>.Instance);

        Assert.Equal(TimeSpan.FromSeconds(90), betting.Window(OnAir()));
        Assert.Equal(TimeSpan.FromSeconds(90), betting.Window(OnAir(duration: TimeSpan.FromMinutes(20))));
        Assert.Equal(TimeSpan.FromSeconds(40), betting.Window(OnAir(duration: TimeSpan.FromMinutes(2))));
        Assert.Equal(BettingSettings.MinWindow, betting.Window(OnAir(duration: TimeSpan.FromSeconds(20))));
    }

    [Fact]
    public async Task Bettors_of_a_resolved_bet_feed_the_leaderboard()
    {
        using var arena = new TestArena();
        var board = new BettorBoard(arena.Contexts, arena.Store);
        var platform = new ReportingBettingPlatform();
        var betting = new BettingService(GameCatalog.Modules, platform,
            new BettingSettings { Enabled = true, VideoDelay = TimeSpan.Zero, ResultsDelay = TimeSpan.Zero }, TimeProvider.System,
            NullLogger<BettingService>.Instance, arena.Contexts, arena.Store, board);

        platform.Predictors.AddRange([
            new("1", "alice", "Alice", "Village", 1000, 2500),
            new("2", "bob", "Bob", "Werewolves", 3000, 0),
        ]);
        var first = OnAir();
        await betting.OnAirAsync(first, default);
        await betting.OffAirAsync(first, "Village", default);

        platform.Predictors.Clear();
        platform.Predictors.AddRange([
            new("1", "alice", "Alice B", "Village", 500, 0),
            new("2", "bob", "Bob", "Werewolves", 200, 900),
        ]);
        var second = OnAir();
        await betting.OnAirAsync(second, default);
        await betting.OffAirAsync(second, "Werewolves", default);

        // A refunded bet adds nobody.
        var third = OnAir();
        await betting.OnAirAsync(third, default);
        await betting.OffAirAsync(third, null, default);

        var net = await board.LeaderboardAsync(null, BettorSort.Net, 10);
        Assert.Equal(2, net.Predictions);
        Assert.Equal(4700, net.PointsUsed);
        Assert.Equal(["Alice B", "Bob"], net.Bettors.Select(b => b.Name));
        Assert.Equal(new BettorStats("alice", "Alice B", 2, 1, 1500, 2500, 1000), net.Bettors[0]);
        Assert.Equal(new BettorStats("bob", "Bob", 2, 1, 3200, 900, -2300), net.Bettors[1]);

        var used = await board.LeaderboardAsync(null, BettorSort.Used, 1);
        Assert.Equal("bob", Assert.Single(used.Bettors).Login);
        Assert.Empty((await board.LeaderboardAsync(DateTime.UtcNow.AddMinutes(1), BettorSort.Net, 10)).Bettors);

        // The ticker: winning bets only, newest first.
        var wins = await board.RecentWinsAsync(10);
        Assert.Equal([("Bob", 7L), ("Alice", 7L)], wins.Select(w => (w.Name, w.MatchNumber)));
        Assert.Equal(900, wins[0].PointsWon);
    }

    [Fact]
    public void Twitch_top_predictors_are_read_with_the_games_answers()
    {
        var bet = new OpenBet("pred-1", new Dictionary<string, string> { ["Village"] = "tw-a", ["Werewolves"] = "tw-b" });
        var json = JsonNode.Parse("""
            {"data":[{"id":"pred-1","status":"RESOLVED","winning_outcome_id":"tw-a","outcomes":[
              {"id":"tw-a","title":"Le village","top_predictors":[
                {"user_id":"11","user_login":"alice","user_name":"Alice","channel_points_used":1000,"channel_points_won":2500}]},
              {"id":"tw-b","title":"Les loups-garous","top_predictors":[
                {"user_id":"22","user_login":"bob","user_name":"Bob","channel_points_used":300,"channel_points_won":null}]}]}]}
            """)!;

        var predictors = TwitchBettingPlatform.Predictors(json, bet);

        Assert.Equal([
            new BetPredictor("11", "alice", "Alice", "Village", 1000, 2500),
            new BetPredictor("22", "bob", "Bob", "Werewolves", 300, 0),
        ], predictors);
        Assert.Empty(TwitchBettingPlatform.Predictors(JsonNode.Parse("""{"data":[]}""")!, bet));
    }

    [Fact]
    public async Task A_skipped_match_goes_off_air_without_result_and_a_played_one_with_its_length()
    {
        using var arena = new TestArena();
        Assert.Equal(CycleOutcome.Completed, await arena.Orchestrator().RunCycleAsync());
        var observer = new RecordingObserver();
        var publisher = new RecordingPublisher();
        var slow = new BroadcastSettings { Speed = 1, MaxGap = TimeSpan.FromSeconds(1), PauseBetweenMatches = TimeSpan.Zero };
        var broadcaster = new ChannelBroadcaster(arena.Store, arena.Registry, new ChannelState(), publisher, slow,
            TimeProvider.System, NullLogger<ChannelBroadcaster>.Instance, observers: [observer]);
        publisher.OnItems = () => broadcaster.Skip();

        Assert.True(await broadcaster.BroadcastNextAsync(default));

        var (match, outcome) = Assert.Single(observer.OffAir);
        Assert.Null(outcome);
        Assert.True(match.Duration > TimeSpan.Zero);
    }

    /// <summary>A played match as it airs: its timeline and the MatchOnAir the channel would announce.</summary>
    private static async Task<(MatchOnAir Match, IReadOnlyList<TimelineItem> Items)> AiredMatchAsync(TestArena arena)
    {
        Assert.Equal(CycleOutcome.Completed, await arena.Orchestrator().RunCycleAsync());
        var entity = (await arena.Store.ListAsync(MatchStatus.Completed, 1, newestFirst: true))[0];
        var record = (await arena.Store.LoadRecordAsync(entity.Id))!;
        var timeline = TimelineBuilder.Build(entity, record, arena.Registry.Get(entity.GameType));
        return (new MatchOnAir(entity.Id, entity.Number, entity.GameType, record.Configuration, "fr", false), timeline.Items);
    }

    private static BettingService SideService(FakeBettingPlatform platform) => new(GameCatalog.Modules, platform,
        new BettingSettings
        {
            Enabled = true, VideoDelay = TimeSpan.Zero, SideBetsShare = 1, SidePauseMin = TimeSpan.Zero, SidePauseMax = TimeSpan.Zero,
            SideBetsPerMatch = 100,
        },
        TimeProvider.System, NullLogger<BettingService>.Instance, random: new Random(3));

    [Fact]
    public async Task Short_bets_open_while_a_match_airs_and_settle_when_their_answer_does()
    {
        using var arena = new TestArena();
        var (match, items) = await AiredMatchAsync(arena);
        var platform = new FakeBettingPlatform();
        var betting = SideService(platform);

        await betting.OnAirAsync(match, default);
        // Five seconds between items: answers further than the window come up.
        for (var aired = 1; aired <= items.Count; aired++)
        {
            var shown = aired;
            await betting.AiredAsync(match, new OnAirProgress(items, shown, i => TimeSpan.FromSeconds(5 * (i - shown + 1))), default);
        }
        await betting.OffAirAsync(match, match.GameType == "werewolf" ? "Village" : null, default);

        Assert.NotEmpty(platform.Opened);
        Assert.DoesNotContain(platform.Opened, p => p.Title == "Qui va gagner la partie ?");
        var recent = betting.Status().Recent;
        Assert.Equal(platform.Opened.Count, recent.Count);
        Assert.Equal(platform.Opened.Count, platform.Resolved.Count + platform.Canceled.Count);
        Assert.All(recent, r => Assert.NotEqual(BetState.Open, r.State));
        Assert.NotEmpty(platform.Resolved);
        Assert.Equal(1, betting.Status().SideBetsShare);
    }

    [Fact]
    public async Task A_short_bet_still_waiting_for_its_answer_is_refunded_when_the_match_is_cut()
    {
        using var arena = new TestArena();
        var (match, items) = await AiredMatchAsync(arena);
        var platform = new FakeBettingPlatform();
        var betting = SideService(platform);

        await betting.OnAirAsync(match, default);
        for (var aired = 1; aired <= items.Count && platform.Opened.Count == 0; aired++)
        {
            var shown = aired;
            await betting.AiredAsync(match, new OnAirProgress(items, shown, i => TimeSpan.FromSeconds(5 * (i - shown + 1))), default);
        }
        await betting.OffAirAsync(match, null, default);

        Assert.Single(platform.Opened);
        Assert.Equal(["bet1"], platform.Canceled);
        Assert.Equal("Partie coupée avant la réponse.", Assert.Single(betting.Status().Recent).Error);
    }

    [Fact]
    public async Task No_short_bet_whose_answer_airs_before_its_window_closes()
    {
        using var arena = new TestArena();
        var (match, items) = await AiredMatchAsync(arena);
        var platform = new FakeBettingPlatform();
        var betting = SideService(platform);

        await betting.OnAirAsync(match, default);
        // The whole match airs in seconds: no answer is far enough.
        for (var aired = 1; aired <= items.Count; aired++)
            await betting.AiredAsync(match, new OnAirProgress(items, aired, _ => TimeSpan.FromSeconds(1)), default);

        Assert.Empty(platform.Opened);
    }

    [Fact]
    public async Task The_intermission_shows_the_bettors_once_every_few_matches()
    {
        using var arena = new TestArena();
        Assert.Equal(CycleOutcome.Completed, await arena.Orchestrator().RunCycleAsync());
        var state = new ChannelState();
        var broadcaster = new ChannelBroadcaster(arena.Store, arena.Registry, state, new RecordingPublisher(),
            new BroadcastSettings { Speed = 1_000_000, MaxGap = TimeSpan.Zero, PauseBetweenMatches = TimeSpan.Zero, BettorsEvery = 2 },
            TimeProvider.System, NullLogger<ChannelBroadcaster>.Instance);

        var shown = new List<bool>();
        for (var i = 0; i < 4; i++)
        {
            Assert.True(await broadcaster.BroadcastNextAsync(default));
            Assert.Equal(ChannelStatus.Intermission, state.Snapshot().Status);
            shown.Add(state.Snapshot().Bettors);
        }

        Assert.Equal([false, true, false, true], shown);
        state.Start(state.Snapshot().Match!, isReplay: true);
        Assert.False(state.Snapshot().Bettors);
    }
}
