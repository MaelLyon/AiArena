using AiArena.Core.Games;
using AiArena.Orchestration.Broadcast;
using Microsoft.Extensions.Logging;

namespace AiArena.Orchestration.Betting;

public sealed class BettingSettings
{
    public const string Section = "Betting";

    /// <summary>Off by default: bets only open once a platform is set up and this is turned on.</summary>
    public bool Enabled { get; set; }

    /// <summary>How long spectators may bet once a match is on air.</summary>
    public TimeSpan Window { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Bets on reruns too. Off: their result can be looked up on the site.</summary>
    public bool OnReplays { get; set; }

    /// <summary>
    /// How far the Twitch video runs behind the site (capture, encoding, Twitch's player). A bet
    /// opens and is settled this long after the site shows the match start or end, so viewers
    /// see the prediction when the match appears on their video, and its result when the end
    /// screen does. Read it in the Twitch player: Settings, Advanced, Video stats, "Latency to
    /// broadcaster", plus a few seconds of capture.
    /// </summary>
    public TimeSpan VideoDelay { get; set; } = TimeSpan.FromSeconds(15);
}

/// <summary>A bet open on the platform: its id and the platform's id of each answer.</summary>
public sealed record OpenBet(string Id, IReadOnlyDictionary<string, string> OutcomeIds);

/// <summary>Where spectators bet with their points (Twitch channel points).</summary>
public interface IBettingPlatform
{
    string Name { get; }

    /// <summary>False until its credentials are set: no bet is attempted.</summary>
    bool IsConfigured { get; }

    Task<OpenBet> OpenAsync(BetProposal proposal, TimeSpan window, CancellationToken ct);

    /// <summary>Pays the points out to those who chose this answer (one of the proposal's ids).</summary>
    Task ResolveAsync(OpenBet bet, string outcomeId, CancellationToken ct);

    /// <summary>Refunds every bet.</summary>
    Task CancelAsync(OpenBet bet, CancellationToken ct);
}

public enum BetState { Open, Resolved, Refunded, Failed }

public sealed record BetRecord(
    long Id, long MatchNumber, string GameType, string Title, IReadOnlyList<BetOutcome> Outcomes,
    BetState State, string? Winner, string? Error, DateTime OpenedAt, DateTime? ClosedAt);

public sealed record BettingStatus(
    bool Enabled, string Platform, bool PlatformConfigured, TimeSpan Window, bool OnReplays, TimeSpan VideoDelay, IReadOnlyList<BetRecord> Recent);

/// <summary>
/// Runs the bets of the channel: opens one when a match goes on air, on the terms its game
/// gives, and settles it when the match goes off air with the winner its game names. Both
/// happen <see cref="BettingSettings.VideoDelay"/> later, when the Twitch video shows them, in
/// the order of the channel, without holding the channel up. Knows no game: everything
/// game-specific comes from <see cref="IGameModule"/>.
/// </summary>
public sealed class BettingService(
    GameModuleCatalog games,
    IBettingPlatform platform,
    BettingSettings settings,
    TimeProvider time,
    ILogger<BettingService> logger) : IChannelObserver
{
    private const int RecentCount = 20;

    private readonly Lock _lock = new();
    private readonly List<BetRecord> _recent = [];
    private (Guid MatchId, OpenBet Bet, long RecordId)? _open;
    private long _nextId;
    // The last deferred step: each one waits for the one before it, so a bet is never settled before it opens.
    private Task _tail = Task.CompletedTask;

    public bool Active => settings.Enabled && platform.IsConfigured;

    public BettingStatus Status()
    {
        lock (_lock)
            return new BettingStatus(settings.Enabled, platform.Name, platform.IsConfigured, settings.Window, settings.OnReplays,
                settings.VideoDelay, _recent.AsEnumerable().Reverse().ToList());
    }

    /// <summary>Done once every step deferred so far has run.</summary>
    public Task Idle
    {
        get
        {
            lock (_lock)
                return _tail;
        }
    }

    public Task OnAirAsync(MatchOnAir match, CancellationToken ct) => Defer(c => OpenAsync(match, c), ct);

    public Task OffAirAsync(MatchOnAir match, string? outcome, CancellationToken ct) => Defer(c => SettleAsync(match, outcome, c), ct);

    /// <summary>
    /// Runs a step once the video shows what the site shows now, after the steps before it.
    /// Returns at once, so the channel goes on; with no delay, once the step has run.
    /// </summary>
    private Task Defer(Func<CancellationToken, Task> step, CancellationToken ct)
    {
        var delay = settings.VideoDelay;
        var due = time.GetUtcNow() + delay;
        Task next;
        lock (_lock)
            _tail = next = RunAsync(_tail, due, step, ct);
        return delay > TimeSpan.Zero ? Task.CompletedTask : next;
    }

    private async Task RunAsync(Task previous, DateTimeOffset due, Func<CancellationToken, Task> step, CancellationToken ct)
    {
        await previous;
        try
        {
            var wait = due - time.GetUtcNow();
            if (wait > TimeSpan.Zero)
                await Task.Delay(wait, time, ct);
            await step(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Bet step failed.");
        }
    }

    private async Task OpenAsync(MatchOnAir match, CancellationToken ct)
    {
        if (!Active || (match.IsReplay && !settings.OnReplays))
            return;
        if (games.Get(match.GameType).Bet(match.Configuration, match.Language) is not { } proposal)
            return;
        proposal = Fit(proposal);

        // One bet at a time: a bet the previous match left open is refunded.
        await RefundOpenAsync("Une autre partie est passée à l'antenne.", ct);

        var record = new BetRecord(Interlocked.Increment(ref _nextId), match.Number, match.GameType, proposal.Title, proposal.Outcomes,
            BetState.Open, null, null, time.GetUtcNow().UtcDateTime, null);
        try
        {
            var bet = await platform.OpenAsync(proposal, settings.Window, ct);
            lock (_lock)
            {
                Add(record);
                _open = (match.MatchId, bet, record.Id);
            }
            logger.LogInformation("Bet opened on {Platform} for match #{Number}.", platform.Name, match.Number);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            lock (_lock)
                Add(record with { State = BetState.Failed, Error = ex.Message, ClosedAt = time.GetUtcNow().UtcDateTime });
            logger.LogError(ex, "Bet for match #{Number} could not be opened.", match.Number);
        }
    }

    private async Task SettleAsync(MatchOnAir match, string? outcome, CancellationToken ct)
    {
        (Guid MatchId, OpenBet Bet, long RecordId) open;
        lock (_lock)
        {
            if (_open is not { } current || current.MatchId != match.MatchId)
                return;
            open = current;
            _open = null;
        }

        var winner = outcome is null ? null : games.Get(match.GameType).BetWinner(match.Configuration, outcome);
        try
        {
            if (winner is not null && open.Bet.OutcomeIds.ContainsKey(winner))
            {
                await platform.ResolveAsync(open.Bet, winner, ct);
                Update(open.RecordId, r => r with { State = BetState.Resolved, Winner = winner });
                logger.LogInformation("Bet of match #{Number} resolved: {Winner}.", match.Number, winner);
            }
            else
            {
                await platform.CancelAsync(open.Bet, ct);
                Update(open.RecordId, r => r with { State = BetState.Refunded, Error = outcome is null ? "Partie sans résultat." : "Aucune réponse gagnante." });
                logger.LogInformation("Bet of match #{Number} refunded.", match.Number);
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            Update(open.RecordId, r => r with { State = BetState.Failed, Error = ex.Message });
            logger.LogError(ex, "Bet of match #{Number} could not be settled.", match.Number);
        }
    }

    private async Task RefundOpenAsync(string reason, CancellationToken ct)
    {
        (Guid MatchId, OpenBet Bet, long RecordId) open;
        lock (_lock)
        {
            if (_open is not { } current)
                return;
            open = current;
            _open = null;
        }
        try
        {
            await platform.CancelAsync(open.Bet, ct);
            Update(open.RecordId, r => r with { State = BetState.Refunded, Error = reason });
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            Update(open.RecordId, r => r with { State = BetState.Failed, Error = ex.Message });
            logger.LogError(ex, "Leftover bet could not be refunded.");
        }
    }

    /// <summary>Keeps a game's terms within the platform's limits instead of failing the bet.</summary>
    private static BetProposal Fit(BetProposal proposal) => new(
        Cut(proposal.Title, BetProposal.MaxTitleLength),
        proposal.Outcomes.Take(BetProposal.MaxOutcomes).Select(o => o with { Label = Cut(o.Label, BetProposal.MaxLabelLength) }).ToList());

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

    /// <summary>The caller holds the lock.</summary>
    private void Add(BetRecord record)
    {
        if (_recent.Count == RecentCount)
            _recent.RemoveAt(0);
        _recent.Add(record);
    }

    private void Update(long id, Func<BetRecord, BetRecord> change)
    {
        lock (_lock)
        {
            var index = _recent.FindIndex(r => r.Id == id);
            if (index >= 0)
                _recent[index] = change(_recent[index]) with { ClosedAt = time.GetUtcNow().UtcDateTime };
        }
    }
}
