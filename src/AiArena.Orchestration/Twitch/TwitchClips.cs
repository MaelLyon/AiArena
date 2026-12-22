using System.Text.Json.Nodes;
using AiArena.Core.Games;
using AiArena.Orchestration.Betting;
using AiArena.Orchestration.Broadcast;
using AiArena.Orchestration.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace AiArena.Orchestration.Twitch;

/// <summary>A clip of the stream, for the site.</summary>
public sealed record ClipInfo(string Id, string Url, Guid MatchId, long MatchNumber, string Title, DateTime CreatedAt);

/// <summary>
/// Clips the stream at the highlights the game names (a death, the end of a match), when the
/// Twitch video shows them: <see cref="BettingSettings.VideoDelay"/> plus a few seconds after
/// the site, so the clip ends just after the moment. A few per match, spaced out; they are kept
/// for the site and announced in the chat. Needs the right clips:edit and a live stream.
/// </summary>
public sealed class TwitchClips(
    TwitchApi api,
    TwitchSettings settings,
    BettingSettings betting,
    GameModuleCatalog games,
    TimeProvider time,
    ILogger<TwitchClips> logger,
    IDbContextFactory<ArenaDbContext>? contexts = null,
    MatchStore? store = null) : IChannelObserver
{
    /// <summary>After the video shows the moment: the clip (the last 30 s) also takes what follows.</summary>
    public static readonly TimeSpan After = TimeSpan.FromSeconds(6);

    private readonly Lock _lock = new();
    private Guid _match;
    private int _seen;
    private int _clips;
    // Highlights of the match on air clipped in this airing: never twice.
    private HashSet<string> _done = [];
    // The match on air was clipped in an earlier airing: a rerun clips nothing more, whatever the
    // titles of its moments now (the rules', then a model's, then a new pick's).
    private bool _clippedBefore;
    // The moments a model picked for the match on air (by event sequence), when it did: clipped instead of the rules'.
    private Dictionary<int, string> _picked = [];
    private DateTimeOffset _lastAt = DateTimeOffset.MinValue;

    private bool Active => settings.Clips && api.IsConnected && api.Grants(TwitchConnection.ClipsScope);

    public async Task OnAirAsync(MatchOnAir match, CancellationToken ct)
    {
        lock (_lock)
            (_match, _seen, _clips, _done, _picked, _clippedBefore) = (match.MatchId, 0, 0, [], [], false);
        if (!Active || contexts is null || store is null)
            return;
        await store.EnsureCreatedAsync(ct);
        await using var db = await contexts.CreateDbContextAsync(ct);
        var clippedBefore = await db.Clips.AsNoTracking().AnyAsync(c => c.MatchId == match.MatchId, ct);
        var curation = await db.Curations.AsNoTracking().FirstOrDefaultAsync(c => c.MatchId == match.MatchId, ct);
        var picked = curation is null ? [] : Highlights.HighlightCurator.Read(curation.Json);
        lock (_lock)
            if (_match == match.MatchId)
            {
                _clippedBefore = clippedBefore;
                _picked = picked.ToDictionary(m => m.Sequence, m => m.Title);
            }
    }

    public Task OffAirAsync(MatchOnAir match, string? outcome, CancellationToken ct) => Task.CompletedTask;

    public Task AiredAsync(MatchOnAir match, OnAirProgress progress, CancellationToken ct)
    {
        if (!Active)
            return Task.CompletedTask;
        var module = games.Find(match.GameType);
        string? title = null;
        lock (_lock)
        {
            if (_match != match.MatchId || module is null || _clippedBefore)
                return Task.CompletedTask;
            for (var i = _seen; i < progress.Aired && i < progress.Items.Count; i++)
                if (progress.Items[i].Event is { } e && Highlight(e, module, match.Language) is { } highlight && Allowed(highlight))
                    title = highlight.Title;
            if (title is not null)
                _done.Add(Stored(title));
            _seen = Math.Max(_seen, progress.Aired);
            if (title is null)
                return Task.CompletedTask;
            _clips++;
            _lastAt = time.GetUtcNow();
        }
        _ = ClipLaterAsync(match, title, betting.VideoDelay + After, ct);
        return Task.CompletedTask;
    }

    /// <summary>The moment an event is: one a model picked for this match, else the game's rule.</summary>
    private Highlight? Highlight(GameEvent e, IGameModule module, string language) =>
        _picked.Count > 0
            ? _picked.TryGetValue(e.Sequence, out var title) ? new Highlight(title, Always: true) : null
            : module.Highlight(e, language);

    private bool Allowed(Highlight highlight) =>
        !_done.Contains(Stored(highlight.Title))
        && (highlight.Always || (_clips < settings.ClipsPerMatch && time.GetUtcNow() - _lastAt >= settings.ClipGap));

    /// <summary>A title as the Clips table keeps it.</summary>
    private static string Stored(string title) => title.Length <= 100 ? title : title[..100];

    private async Task ClipLaterAsync(MatchOnAir match, string title, TimeSpan delay, CancellationToken ct)
    {
        try
        {
            await Task.Delay(delay, time, ct);
            var clip = await CreateAsync(match, title, ct);
            if (clip is null)
                return;
            await TwitchChat.SayAsync(api, $"🎬 {title} : {clip.Url}", null, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (TwitchException ex) when (ex.Status == 404)
        {
            // The stream is offline: nothing to clip.
            logger.LogDebug("No clip: the stream is offline.");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Clip of match #{Number} not made.", match.Number);
        }
    }

    private async Task<ClipInfo?> CreateAsync(MatchOnAir match, string title, CancellationToken ct)
    {
        var broadcaster = await api.BroadcasterIdAsync(ct);
        var created = (await api.SendAsync(HttpMethod.Post, $"/clips?broadcaster_id={broadcaster}", new JsonObject(), ct))["data"]?[0];
        if (created?["id"]?.GetValue<string>() is not { Length: > 0 } id)
            return null;
        var clip = new ClipInfo(id, Url(id), match.MatchId, match.Number, Stored(title), time.GetUtcNow().UtcDateTime);
        logger.LogInformation("Clip of match #{Number}: {Title}.", match.Number, title);
        if (contexts is not null && store is not null)
        {
            await store.EnsureCreatedAsync(ct);
            await using var db = await contexts.CreateDbContextAsync(ct);
            db.Clips.Add(new ClipEntity { Id = id, MatchId = match.MatchId, MatchNumber = match.Number, Title = clip.Title, CreatedAt = clip.CreatedAt });
            await db.SaveChangesAsync(ct);
        }
        return clip;
    }

    /// <summary>The latest clips, newest first.</summary>
    public async Task<IReadOnlyList<ClipInfo>> RecentAsync(int limit, CancellationToken ct = default)
    {
        if (contexts is null || store is null)
            return [];
        await store.EnsureCreatedAsync(ct);
        await using var db = await contexts.CreateDbContextAsync(ct);
        return (await db.Clips.AsNoTracking().OrderByDescending(c => c.CreatedAt).Take(limit).ToListAsync(ct))
            .Select(c => new ClipInfo(c.Id, Url(c.Id), c.MatchId, c.MatchNumber, c.Title, c.CreatedAt)).ToList();
    }

    public static string Url(string id) => $"https://clips.twitch.tv/{Uri.EscapeDataString(id)}";
}
