using AiArena.Core.Games;
using AiArena.Core.Matches;
using AiArena.Games;
using AiArena.Orchestration.Betting;
using AiArena.Orchestration.Broadcast;
using AiArena.Orchestration.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AiArena.Orchestration.Tests;

internal sealed class FakeBettingPlatform : IBettingPlatform
{
    public bool IsConfigured { get; set; } = true;
    public bool FailOpen { get; set; }
    public List<BetProposal> Opened { get; } = [];
    public List<(string Bet, string Outcome)> Resolved { get; } = [];
    public List<string> Canceled { get; } = [];

    public string Name => "Fake";

    public Task<OpenBet> OpenAsync(BetProposal proposal, TimeSpan window, CancellationToken ct)
    {
        if (FailOpen)
            throw new HttpRequestException("Platform down.");
        Opened.Add(proposal);
        return Task.FromResult(new OpenBet($"bet{Opened.Count}", proposal.Outcomes.ToDictionary(o => o.Id, o => "p-" + o.Id)));
    }

    public Task ResolveAsync(OpenBet bet, string outcomeId, CancellationToken ct)
    {
        Resolved.Add((bet.Id, outcomeId));
        return Task.CompletedTask;
    }

    public Task CancelAsync(OpenBet bet, CancellationToken ct)
    {
        Canceled.Add(bet.Id);
        return Task.CompletedTask;
    }
}

internal sealed class RecordingObserver : IChannelObserver
{
    public List<MatchOnAir> OnAir { get; } = [];
    public List<(MatchOnAir Match, string? Outcome)> OffAir { get; } = [];

    public Task OnAirAsync(MatchOnAir match, CancellationToken ct)
    {
        OnAir.Add(match);
        return Task.CompletedTask;
    }

    public Task OffAirAsync(MatchOnAir match, string? outcome, CancellationToken ct)
    {
        OffAir.Add((match, outcome));
        return Task.CompletedTask;
    }
}

public class BettingTests
{
    private static readonly GameConfiguration Werewolf = new("werewolf", 8, 1, new Dictionary<string, string>());

    private static MatchOnAir OnAir(bool isReplay = false, string language = "fr") =>
        new(Guid.NewGuid(), 7, "werewolf", Werewolf, language, isReplay);

    private static BettingService Service(FakeBettingPlatform platform, bool enabled = true, bool onReplays = false) =>
        new(GameCatalog.Modules, platform, new BettingSettings { Enabled = enabled, OnReplays = onReplays, VideoDelay = TimeSpan.Zero },
            TimeProvider.System, NullLogger<BettingService>.Instance);

    [Fact]
    public async Task Bets_open_and_settle_when_the_video_shows_the_match_without_holding_the_channel()
    {
        var platform = new FakeBettingPlatform();
        var clock = new FakeTimeProvider();
        var betting = new BettingService(GameCatalog.Modules, platform,
            new BettingSettings { Enabled = true, VideoDelay = TimeSpan.FromSeconds(15) }, clock, NullLogger<BettingService>.Instance);
        var match = OnAir();

        // The channel goes on at once: nothing is open while the video still shows the previous screen.
        await betting.OnAirAsync(match, default);
        clock.Advance(TimeSpan.FromSeconds(14));
        Assert.Empty(platform.Opened);
        clock.Advance(TimeSpan.FromSeconds(1));
        await betting.Idle;
        Assert.Single(platform.Opened);

        // A short match: its end is on the site before the bet even opened on the video.
        var quick = OnAir();
        await betting.OffAirAsync(match, "Village", default);
        await betting.OnAirAsync(quick, default);
        await betting.OffAirAsync(quick, "Werewolves", default);
        clock.Advance(TimeSpan.FromSeconds(10));
        Assert.Empty(platform.Resolved);
        clock.Advance(TimeSpan.FromSeconds(5));
        await betting.Idle;

        Assert.Equal([("bet1", "Village"), ("bet2", "Werewolves")], platform.Resolved);
        Assert.Equal(TimeSpan.FromSeconds(15), betting.Status().VideoDelay);
    }

    [Fact]
    public async Task The_video_delay_set_by_the_administration_survives_a_restart()
    {
        using var arena = new TestArena();
        BettingService Make() => new(GameCatalog.Modules, new FakeBettingPlatform(), new BettingSettings(), TimeProvider.System,
            NullLogger<BettingService>.Instance, arena.Contexts, arena.Store);

        await Make().SetVideoDelayAsync(TimeSpan.FromSeconds(42));
        var restarted = Make();
        Assert.Equal(TimeSpan.FromSeconds(30), restarted.Status().VideoDelay);
        await restarted.LoadAsync();

        Assert.Equal(TimeSpan.FromSeconds(42), restarted.Status().VideoDelay);
        await restarted.SetVideoDelayAsync(TimeSpan.FromHours(1));
        Assert.Equal(BettingSettings.MaxVideoDelay, restarted.Status().VideoDelay);
    }

    [Fact]
    public async Task A_new_match_opens_a_bet_on_the_terms_of_its_game_and_pays_the_winner()
    {
        var platform = new FakeBettingPlatform();
        var betting = Service(platform);
        var match = OnAir();

        await betting.OnAirAsync(match, default);
        await betting.OffAirAsync(match, "Werewolves", default);

        Assert.Equal("Qui va gagner la partie ?", Assert.Single(platform.Opened).Title);
        Assert.Equal(("bet1", "Werewolves"), Assert.Single(platform.Resolved));
        var record = Assert.Single(betting.Status().Recent);
        Assert.Equal(BetState.Resolved, record.State);
        Assert.Equal("Werewolves", record.Winner);
    }

    [Theory]
    [InlineData("Draw")]
    [InlineData(null)]
    public async Task A_match_without_winner_refunds_the_bets(string? outcome)
    {
        var platform = new FakeBettingPlatform();
        var betting = Service(platform);
        var match = OnAir();

        await betting.OnAirAsync(match, default);
        await betting.OffAirAsync(match, outcome, default);

        Assert.Equal(["bet1"], platform.Canceled);
        Assert.Empty(platform.Resolved);
        Assert.Equal(BetState.Refunded, Assert.Single(betting.Status().Recent).State);
    }

    [Fact]
    public async Task No_bet_while_disabled_unconfigured_or_on_a_rerun()
    {
        var platform = new FakeBettingPlatform();
        await Service(platform, enabled: false).OnAirAsync(OnAir(), default);
        await Service(platform).OnAirAsync(OnAir(isReplay: true), default);
        platform.IsConfigured = false;
        await Service(platform).OnAirAsync(OnAir(), default);

        Assert.Empty(platform.Opened);
    }

    [Fact]
    public async Task An_instance_without_bets_says_why_and_never_opens_one()
    {
        var platform = new FakeBettingPlatform();
        var betting = new BettingService(GameCatalog.Modules, platform,
            new BettingSettings { Enabled = true, Unavailable = "Paris réservés à prd.", VideoDelay = TimeSpan.Zero },
            TimeProvider.System, NullLogger<BettingService>.Instance);

        await betting.OnAirAsync(OnAir(), default);

        Assert.Empty(platform.Opened);
        Assert.False(betting.Active);
        Assert.Equal("Paris réservés à prd.", betting.Status().Unavailable);
    }

    [Fact]
    public async Task Reruns_get_bets_when_allowed()
    {
        var platform = new FakeBettingPlatform();
        await Service(platform, onReplays: true).OnAirAsync(OnAir(isReplay: true), default);

        Assert.Single(platform.Opened);
    }

    [Fact]
    public async Task A_bet_left_open_is_refunded_when_the_next_match_airs()
    {
        var platform = new FakeBettingPlatform();
        var betting = Service(platform);

        await betting.OnAirAsync(OnAir(), default);
        await betting.OnAirAsync(OnAir(), default);

        Assert.Equal(["bet1"], platform.Canceled);
        Assert.Equal(2, platform.Opened.Count);
    }

    [Fact]
    public async Task A_platform_failure_is_recorded_and_never_thrown()
    {
        var platform = new FakeBettingPlatform { FailOpen = true };
        var betting = Service(platform);
        var match = OnAir();

        await betting.OnAirAsync(match, default);
        await betting.OffAirAsync(match, "Village", default);

        var record = Assert.Single(betting.Status().Recent);
        Assert.Equal(BetState.Failed, record.State);
        Assert.Equal("Platform down.", record.Error);
    }

    [Fact]
    public async Task The_channel_tells_its_observers_when_a_match_goes_on_and_off_air()
    {
        using var arena = new TestArena();
        Assert.Equal(CycleOutcome.Completed, await arena.Orchestrator().RunCycleAsync());
        var match = (await arena.Store.ListAsync(MatchStatus.Completed, 1, newestFirst: true))[0];
        var observer = new RecordingObserver();
        var broadcaster = new ChannelBroadcaster(arena.Store, arena.Registry, new ChannelState(), new RecordingPublisher(),
            new BroadcastSettings { Speed = 1_000_000, MaxGap = TimeSpan.Zero, PauseBetweenMatches = TimeSpan.Zero },
            TimeProvider.System, NullLogger<ChannelBroadcaster>.Instance, observers: [observer]);

        Assert.True(await broadcaster.BroadcastNextAsync(default));

        var onAir = Assert.Single(observer.OnAir);
        Assert.Equal(match.Id, onAir.MatchId);
        Assert.False(onAir.IsReplay);
        Assert.Equal(match.Seats.Count, onAir.Configuration.PlayerCount);
        var (offAir, outcome) = Assert.Single(observer.OffAir);
        Assert.Same(onAir, offAir);
        Assert.Equal(match.Outcome, outcome);
    }
}
