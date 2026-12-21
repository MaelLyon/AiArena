using AiArena.Core.Games;
using AiArena.Core.Matches;
using AiArena.Orchestration.Persistence;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AiArena.Orchestration.Broadcast;

public sealed class BroadcastSettings
{
    public const string Section = "Broadcast";

    /// <summary>Playback speed of virtual time: 1 is the pace the players "lived".</summary>
    public double Speed { get; set; } = 1.0;

    /// <summary>
    /// Longest wait between two items, so silences do not drag on. A silence cut short makes the
    /// discussion clock jump: 45 s covers the pauses of a debate (players thinking), so the clock
    /// runs steadily; the live lead (LiveDelay) absorbs the slower pace.
    /// </summary>
    public TimeSpan MaxGap { get; set; } = TimeSpan.FromSeconds(45);

    public TimeSpan PauseBetweenMatches { get; set; } = TimeSpan.FromSeconds(20);

    /// <summary>Shows past matches again when no new one is ready, so the channel never goes dark.</summary>
    public bool ReplayWhenIdle { get; set; } = true;

    public TimeSpan IdlePollInterval { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Airs a match while it is still being played, once it has been played this long: its
    /// lead keeps the broadcast from waiting for the players. Null: only completed matches air.
    /// Three minutes: a model may think for two minutes over one decision (DecisionTimeoutSeconds).
    /// </summary>
    public TimeSpan? LiveDelay { get; set; } = TimeSpan.FromMinutes(3);

    /// <summary>How often a match aired while played is read again for its new decisions.</summary>
    public TimeSpan LivePollInterval { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>How often a rerun looks for a new match to give way to.</summary>
    public TimeSpan RerunCheckInterval { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The intermission shows the bettors' leaderboard once every this many matches that end
    /// normally (a skipped one is too short); 0 never. Three: about once every 45 minutes to an
    /// hour, often enough to be seen, rare enough to leave each match its end screen.
    /// </summary>
    public int BettorsEvery { get; set; } = 3;
}

public enum ChannelStatus { Idle, Live, Intermission }

/// <summary>What a spectator who connects now needs: the current match and what was already shown.</summary>
/// <param name="Bettors">This intermission also shows the bettors' leaderboard.</param>
public sealed record ChannelSnapshot(ChannelStatus Status, MatchTimeline? Match, bool IsReplay, IReadOnlyList<TimelineItem> Items, bool Bettors = false);

/// <summary>Where the broadcast stands. Thread-safe: the hub reads it while the broadcaster writes.</summary>
public sealed class ChannelState
{
    private readonly Lock _lock = new();
    private ChannelStatus _status = ChannelStatus.Idle;
    private MatchTimeline? _match;
    private bool _isReplay;
    private int _position;
    private bool _bettors;

    public void Start(MatchTimeline match, bool isReplay)
    {
        lock (_lock) (_status, _match, _isReplay, _position, _bettors) = (ChannelStatus.Live, match, isReplay, 0, false);
    }

    public void Advance(int position)
    {
        lock (_lock) _position = position;
    }

    /// <summary>A longer timeline of the match on air: it is still being played.</summary>
    public void Extend(MatchTimeline match)
    {
        lock (_lock) _match = match;
    }

    /// <param name="bettors">The intermission also shows the bettors' leaderboard.</param>
    public void End(bool bettors = false)
    {
        lock (_lock) (_status, _bettors) = (ChannelStatus.Intermission, bettors);
    }

    public void Idle()
    {
        lock (_lock) (_status, _match, _position, _bettors) = (ChannelStatus.Idle, null, 0, false);
    }

    public ChannelSnapshot Snapshot()
    {
        lock (_lock)
        {
            if (_match is null)
                return new ChannelSnapshot(_status, null, false, []);
            // Results stay hidden until the match is over on screen.
            var match = _status == ChannelStatus.Live ? _match.Header() : _match with { Items = [] };
            return new ChannelSnapshot(_status, match, _isReplay, _match.Items.Take(_position).ToList(),
                _bettors && _status == ChannelStatus.Intermission);
        }
    }
}

/// <summary>Sends broadcast messages to spectators: SignalR in the server, a list in tests.</summary>
public interface IChannelPublisher
{
    Task MatchStartedAsync(MatchTimeline header, bool isReplay, CancellationToken ct);
    Task ItemsAsync(IReadOnlyList<TimelineItem> items, CancellationToken ct);
    Task MatchEndedAsync(MatchTimeline result, CancellationToken ct);
}

/// <summary>A match as it goes on air, for the site features that follow the broadcast (bets...).</summary>
/// <param name="Language">The language most players write in.</param>
/// <param name="Duration">How long it will be on air, when known: a match already played.</param>
/// <param name="Models">The model of each seat ("provider:model", "random" for a simulated player).</param>
public sealed record MatchOnAir(
    Guid MatchId, long Number, string GameType, GameConfiguration Configuration, string Language, bool IsReplay, TimeSpan? Duration = null,
    IReadOnlyList<string>? Models = null);

/// <summary>Where the match on air stands: every item known so far, the first <see cref="Aired"/> on screen.</summary>
/// <param name="Until">How long until an item (by index) reaches the screen, at the channel's pace.</param>
public sealed record OnAirProgress(IReadOnlyList<TimelineItem> Items, int Aired, Func<int, TimeSpan> Until);

/// <summary>
/// Follows what spectators see: a match goes on air, then off air. Called by the channel in
/// order; a failing observer never stops the broadcast.
/// </summary>
public interface IChannelObserver
{
    Task OnAirAsync(MatchOnAir match, CancellationToken ct);

    /// <summary>
    /// Items of the match on air just reached the screen. Called often: keep it cheap.
    /// </summary>
    Task AiredAsync(MatchOnAir match, OnAirProgress progress, CancellationToken ct) => Task.CompletedTask;

    /// <param name="outcome">How the match ended, now shown on screen. Null when it has no
    /// result: still being played when skipped, or stopped before its end.</param>
    Task OffAirAsync(MatchOnAir match, string? outcome, CancellationToken ct);
}

/// <summary>
/// The channel: shows matches one after another, at the pace of their virtual time.
/// Generation is separate: this only reads saved matches. A match being played airs once it
/// has a lead (LiveDelay), and the channel waits for it when it catches up; old matches are
/// replayed when no new match is ready.
/// </summary>
public sealed class ChannelBroadcaster(
    MatchStore store,
    GameRegistry registry,
    ChannelState state,
    IChannelPublisher publisher,
    BroadcastSettings settings,
    TimeProvider time,
    ILogger<ChannelBroadcaster> logger,
    ArenaMetrics? metrics = null,
    ArenaSettings? arena = null,
    IEnumerable<IChannelObserver>? observers = null,
    GameModuleCatalog? games = null) : BackgroundService
{
    /// <summary>Pause after a skipped match: its end screen stays briefly, then the next one airs.</summary>
    public static readonly TimeSpan PauseAfterSkip = TimeSpan.FromSeconds(5);

    /// <summary>Failed reads in a row of a match being played before its broadcast gives up.</summary>
    private const int MaxReadFailures = 5;

    private readonly Lock _skipLock = new();
    // Matches ended normally since the bettors' leaderboard was last shown.
    private int _sinceBettors;
    private CancellationTokenSource _skip = new();

    /// <summary>
    /// Ends the match on air now (its result is shown), or the pause after it, and moves on to
    /// the next match. False when nothing is on air.
    /// </summary>
    public bool Skip()
    {
        if (state.Snapshot().Status == ChannelStatus.Idle)
            return false;
        lock (_skipLock)
            _skip.Cancel();
        logger.LogInformation("Broadcast skipped by an administrator.");
        return true;
    }

    /// <summary>A token for the next stretch of broadcast, cancelled by <see cref="Skip"/>.</summary>
    private CancellationToken SkipToken()
    {
        lock (_skipLock)
        {
            if (_skip.IsCancellationRequested)
            {
                _skip.Dispose();
                _skip = new CancellationTokenSource();
            }
            return _skip.Token;
        }
    }

    /// <summary>Waits, unless skipped. True when skipped; shutdown still throws.</summary>
    private async Task<bool> DelayAsync(TimeSpan delay, CancellationToken skip, CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, skip);
        try
        {
            await Task.Delay(delay, time, linked.Token);
            return false;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return true;
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await store.EnsureCreatedAsync(stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            metrics?.ChannelBeat(time.GetUtcNow());
            try
            {
                if (!await BroadcastNextAsync(stoppingToken))
                {
                    state.Idle();
                    await Task.Delay(settings.IdlePollInterval, time, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Broadcast failed.");
                state.Idle();
                await Task.Delay(settings.IdlePollInterval, time, stoppingToken);
            }
        }
    }

    /// <summary>Shows one match to the end. False when there is nothing to show.</summary>
    public async Task<bool> BroadcastNextAsync(CancellationToken ct)
    {
        // Reruns in the channel's languages first: older matches may be in another one.
        var match = await store.NextToBroadcastAsync(settings.ReplayWhenIdle, ct, arena?.EffectiveLanguages, LiveSince());
        if (match is null)
            return false;
        var definition = registry.Get(match.GameType);
        var playing = match.Status == MatchStatus.Running;
        var timeline = (await TimelineOfAsync(match.Id, definition, ct)
            ?? throw new InvalidOperationException($"Match {match.Id} has no record.")).Timeline;
        var isReplay = match.BroadcastCount > 0;
        var onAir = new MatchOnAir(match.Id, match.Number, match.GameType,
            ArenaJson.Deserialize<GameConfiguration>(match.ConfigurationJson), MainLanguage(match), isReplay,
            playing ? null : AiringTime(timeline.Items, 0, timeline.Items.Count - 1),
            match.Seats.OrderBy(s => s.Seat).Select(s => s.Model).ToList());

        await store.MarkBroadcastAsync(match.Id, time.GetUtcNow().UtcDateTime, ct);
        state.Start(timeline, isReplay);
        await publisher.MatchStartedAsync(timeline.Header(), isReplay, ct);
        metrics?.Broadcast(isReplay);
        logger.LogInformation("On air: match #{Number}{Replay}.", match.Number, isReplay ? " (replay)" : "");
        await NotifyAsync(o => o.OnAirAsync(onAir, ct), ct);

        var skip = SkipToken();
        var skipped = false;
        var clock = 0L;
        var position = 0;
        var nextCheck = time.GetUtcNow() + settings.RerunCheckInterval;
        var readFailures = 0;
        while (true)
        {
            // A rerun gives way as soon as a new match can air.
            if (isReplay && time.GetUtcNow() >= nextCheck)
            {
                nextCheck = time.GetUtcNow() + settings.RerunCheckInterval;
                if (await store.NextToBroadcastAsync(false, ct, null, LiveSince()) is not null)
                {
                    logger.LogInformation("Rerun of match #{Number} cut: a new match is ready.", match.Number);
                    skipped = true;
                    break;
                }
            }
            if (position >= timeline.Items.Count)
            {
                if (!playing)
                    break;
                // Caught up with the players: wait for their next decisions.
                if (await DelayAsync(settings.LivePollInterval, skip, ct))
                {
                    skipped = true;
                    break;
                }
                (MatchTimeline Timeline, MatchStatus Status)? latest;
                try
                {
                    latest = await TimelineOfAsync(match.Id, definition, ct);
                    readFailures = 0;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested && ++readFailures < MaxReadFailures)
                {
                    // A passing database error (a lock, a lost connection): read again at the next poll.
                    logger.LogWarning(ex, "Match #{Number} could not be read again; retrying.", match.Number);
                    continue;
                }
                if (latest is null)
                    break;
                timeline = latest.Value.Timeline;
                playing = latest.Value.Status == MatchStatus.Running;
                state.Extend(timeline);
                continue;
            }
            var at = timeline.Items[position].TimeMs;
            var wait = TimeSpan.FromMilliseconds((at - clock) / settings.Speed);
            if (wait > TimeSpan.Zero && await DelayAsync(wait < settings.MaxGap ? wait : settings.MaxGap, skip, ct))
            {
                skipped = true;
                break;
            }
            clock = at;

            var end = position;
            while (end < timeline.Items.Count && timeline.Items[end].TimeMs == at)
                end++;
            var batch = timeline.Items.Skip(position).Take(end - position).ToList();
            position = end;
            state.Advance(position);
            await publisher.ItemsAsync(batch, ct);
            metrics?.ChannelBeat(time.GetUtcNow());
            var aired = timeline.Items;
            var shown = position;
            await NotifyAsync(o => o.AiredAsync(onAir, new OnAirProgress(aired, shown, i => AiringTime(aired, shown, i)), ct), ct);
        }

        var bettors = !skipped && settings.BettorsEvery > 0 && ++_sinceBettors >= settings.BettorsEvery;
        if (bettors)
            _sinceBettors = 0;
        state.End(bettors);
        await publisher.MatchEndedAsync(timeline with { Items = [] }, ct);
        // Cut short (a rerun giving way, a skip): spectators did not see it end, its bets are refunded.
        await NotifyAsync(o => o.OffAirAsync(onAir, playing || skipped ? null : timeline.Outcome, ct), ct);
        await DelayAsync(skipped ? PauseAfterSkip : settings.PauseBetweenMatches, SkipToken(), ct);
        return true;
    }

    private async Task NotifyAsync(Func<IChannelObserver, Task> call, CancellationToken ct)
    {
        foreach (var observer in observers ?? [])
        {
            try
            {
                await call(observer);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogError(ex, "{Observer} failed.", observer.GetType().Name);
            }
        }
    }

    /// <summary>
    /// How long from the airing of item <paramref name="from"/> - 1 until item <paramref name="to"/>
    /// airs: virtual time at the channel's speed, silences cut to MaxGap.
    /// </summary>
    private TimeSpan AiringTime(IReadOnlyList<TimelineItem> items, int from, int to)
    {
        var total = TimeSpan.Zero;
        var clock = from > 0 && from <= items.Count ? items[from - 1].TimeMs : 0L;
        for (var i = Math.Max(0, from); i <= to && i < items.Count; i++)
        {
            var wait = TimeSpan.FromMilliseconds((items[i].TimeMs - clock) / settings.Speed);
            if (wait > TimeSpan.Zero)
                total += wait < settings.MaxGap ? wait : settings.MaxGap;
            clock = Math.Max(clock, items[i].TimeMs);
        }
        return total;
    }

    private static string MainLanguage(MatchEntity match) =>
        match.Seats.GroupBy(s => s.Language).OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => g.Key).FirstOrDefault(l => l.Length > 0) ?? "en";

    /// <summary>Matches being played since before this time can air; null when none may.</summary>
    private DateTime? LiveSince() => settings.LiveDelay is { } delay ? time.GetUtcNow().UtcDateTime - delay : null;

    /// <summary>The timeline of a match as saved now: complete once played, a prefix while played.</summary>
    private async Task<(MatchTimeline Timeline, MatchStatus Status)?> TimelineOfAsync(Guid id, IGameDefinition definition, CancellationToken ct)
    {
        if (await store.LoadProgressAsync(id, ct) is not { } progress)
            return null;
        var timeline = progress.Match.Status == MatchStatus.Completed && await store.LoadRecordAsync(id, ct) is { } record
            ? TimelineBuilder.Build(progress.Match, record, definition)
            : TimelineBuilder.Build(progress.Match, progress.Configuration, progress.Actions, definition);
        // Spread the players' messages, so a burst does not pass in a second and leave a silence.
        if (games?.Find(timeline.GameType) is { } module)
            timeline = TimelinePacer.Pace(timeline, module.ReadingTime);
        return (timeline, progress.Match.Status);
    }
}
