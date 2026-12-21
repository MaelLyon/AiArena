using System.Globalization;
using System.Text.Json.Nodes;
using AiArena.Orchestration.Betting;
using AiArena.Orchestration.Broadcast;
using Microsoft.Extensions.Logging;

namespace AiArena.Orchestration.Twitch;

/// <summary>Who wrote a chat command.</summary>
public sealed record Chatter(string UserId, string Login, string Name);

/// <summary>
/// Answers the chat's commands as the channel: !pari (the prediction open now), !classement
/// (the best bettors), !moi (your own line), !partie (the match on air), !arena (what this is).
/// English names work too. Each answer waits a little before it can be given again, so a
/// busy chat is never flooded.
/// </summary>
public sealed class ChatCommands(
    TwitchApi api,
    TwitchSettings settings,
    ArenaSettings arena,
    BettingService betting,
    BettorBoard board,
    ChannelState channel,
    TimeProvider time,
    ILogger<ChatCommands> logger) : ITwitchEventHandler
{
    public const int MaxLength = 500;
    private static readonly TimeSpan SameAnswer = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan SameChatter = TimeSpan.FromSeconds(30);

    private readonly Lock _lock = new();
    private readonly Dictionary<string, DateTimeOffset> _last = [];

    public string Type => "channel.chat.message";

    public bool Wanted => settings.ChatCommands && api.Grants(TwitchConnection.ReadChatScope) && api.Grants(TwitchConnection.WriteChatScope);

    public JsonObject Condition(string broadcasterId) => new() { ["broadcaster_user_id"] = broadcasterId, ["user_id"] = broadcasterId };

    public async Task HandleAsync(JsonObject payload, CancellationToken ct)
    {
        var text = payload["message"]?["text"]?.GetValue<string>()?.Trim();
        if (text is null || !text.StartsWith('!'))
            return;
        var chatter = new Chatter(payload["chatter_user_id"]?.GetValue<string>() ?? "", payload["chatter_user_login"]?.GetValue<string>() ?? "",
            payload["chatter_user_name"]?.GetValue<string>() ?? "");
        if (await AnswerAsync(text, chatter, ct) is not { } answer)
            return;
        var broadcaster = await api.BroadcasterIdAsync(ct);
        await api.SendAsync(HttpMethod.Post, "/chat/messages", new JsonObject
        {
            ["broadcaster_id"] = broadcaster,
            ["sender_id"] = broadcaster,
            ["message"] = answer.Length <= MaxLength ? answer : answer[..(MaxLength - 1)] + "…",
            ["reply_parent_message_id"] = payload["message_id"]?.GetValue<string>(),
        }, ct);
    }

    /// <summary>The answer to a chat message, or null: not a command, or answered too recently.</summary>
    public async Task<string?> AnswerAsync(string text, Chatter chatter, CancellationToken ct = default)
    {
        var command = text.TrimStart('!').Split(' ', 2)[0].ToLowerInvariant();
        var fr = arena.EffectiveLanguages[0].StartsWith("fr", StringComparison.OrdinalIgnoreCase);
        var site = settings.Site;
        Func<Task<string?>>? answer = command switch
        {
            "pari" or "bet" or "prediction" or "prédiction" => () => Task.FromResult<string?>(Bet(fr)),
            "classement" or "top" or "leaderboard" => () => TopAsync(fr, site, ct),
            "moi" or "me" or "points" => () => MineAsync(chatter, fr, ct),
            "partie" or "game" or "match" => () => Task.FromResult<string?>(Match(fr, site)),
            "arena" or "aide" or "help" or "commandes" or "commands" => () => Task.FromResult<string?>(Help(fr, site)),
            _ => null,
        };
        if (answer is null)
            return null;
        // !moi answers each spectator; the others are the same for everyone.
        var key = command is "moi" or "me" or "points" ? $"me:{chatter.UserId}" : command;
        lock (_lock)
        {
            var now = time.GetUtcNow();
            if (_last.TryGetValue(key, out var at) && now - at < (key.StartsWith("me:") ? SameChatter : SameAnswer))
                return null;
            _last[key] = now;
            if (_last.Count > 2000)
                foreach (var old in _last.Where(p => now - p.Value > SameChatter).Select(p => p.Key).ToList())
                    _last.Remove(old);
        }
        try
        {
            return await answer();
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Chat command {Command} failed.", command);
            return null;
        }
    }

    private string Bet(bool fr)
    {
        if (betting.Current is not { } bet)
            return fr
                ? "Pas de prédiction ouverte pour l'instant : chaque partie en lance une (qui va gagner, ou des questions courtes en cours de partie). Restez à l'affût !"
                : "No prediction open right now: every game starts one (who wins, or short questions while it plays). Stay tuned!";
        var answers = string.Join(" / ", bet.Outcomes.Select(o => o.Label));
        return fr
            ? $"Prédiction en cours : « {bet.Title} » ({answers}). Misez vos points de chaîne dans la prédiction en haut du chat !"
            : $"Prediction open: \"{bet.Title}\" ({answers}). Bet your channel points in the prediction above the chat!";
    }

    private async Task<string?> TopAsync(bool fr, string? site, CancellationToken ct)
    {
        var top = (await board.LeaderboardAsync(null, BettorSort.Net, 5, ct)).Bettors;
        var link = site is null ? "" : fr ? $" · Classement complet : {site}/#/bettors" : $" · Full leaderboard: {site}/#/bettors";
        if (top.Count == 0)
            return (fr ? "Personne au classement pour l'instant : à vous de jouer !" : "Nobody on the leaderboard yet: your turn!") + link;
        var lines = top.Select((b, i) => $"{i + 1}. {b.Name} {Signed(b.Net, fr)}");
        return (fr ? "Meilleurs parieurs : " : "Top bettors: ") + string.Join(" · ", lines) + link;
    }

    private async Task<string?> MineAsync(Chatter chatter, bool fr, CancellationToken ct)
    {
        if (chatter.UserId.Length == 0)
            return null;
        if (await board.StatsOfAsync(chatter.UserId, ct) is not var (stats, rank))
            return fr
                ? $"@{chatter.Name} pas encore au classement. Twitch ne nous nomme que les 10 plus gros parieurs de chaque réponse : misez un peu plus fort !"
                : $"@{chatter.Name} not on the leaderboard yet. Twitch only names the 10 biggest bettors of each answer: bet a bit more!";
        return fr
            ? $"@{chatter.Name} {stats.Bets} pari(s), {stats.Wins} gagné(s), {Signed(stats.Net, fr)} pts · {rank}e au classement"
            : $"@{chatter.Name} {stats.Bets} bet(s), {stats.Wins} won, {Signed(stats.Net, fr)} pts · rank {rank}";
    }

    private string Match(bool fr, string? site)
    {
        var now = channel.Snapshot();
        if (now.Match is not { } match)
            return fr ? "Aucune partie à l'antenne : la prochaine se prépare." : "No game on air: the next one is being prepared.";
        var models = string.Join(", ", StreamTitle.Models(match.Seats.Select(s => s.Model), fr));
        var replay = now.IsReplay ? fr ? " (rediffusion)" : " (rerun)" : "";
        var link = site is null ? "" : $" · {site}/#/replay/{match.MatchId}";
        return fr
            ? $"Partie #{match.Number}{replay} : {match.Seats.Count} joueurs, {models}{link}"
            : $"Game #{match.Number}{replay}: {match.Seats.Count} players, {models}{link}";
    }

    private static string Help(bool fr, string? site) => fr
        ? $"Des IA jouent au Loup-garou en continu, et vous pariez vos points de chaîne sur la partie. Commandes : !pari !classement !moi !partie{(site is null ? "" : $" · Site : {site}")}"
        : $"AIs play Werewolf around the clock, and you bet your channel points on the game. Commands: !bet !top !me !game{(site is null ? "" : $" · Site: {site}")}";

    private static string Signed(long points, bool fr) =>
        (points > 0 ? "+" : "") + points.ToString("N0", fr ? CultureInfo.GetCultureInfo("fr-FR") : CultureInfo.InvariantCulture);
}
