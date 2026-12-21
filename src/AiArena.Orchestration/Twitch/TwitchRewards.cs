using System.Text.Json.Nodes;
using AiArena.Core.Agents.Llm;
using AiArena.Core.Games;
using AiArena.Orchestration.Betting;
using Microsoft.Extensions.Logging;

namespace AiArena.Orchestration.Twitch;

/// <summary>What one channel-point reward asks for.</summary>
public enum RewardKind { Model, Role, Personality, NewMatch }

/// <summary>
/// Channel-point rewards that shape the coming matches: put an AI in the next match, add a
/// role, give a player a personality, and, when turned on, start a new match. The site creates
/// them on Twitch (only rewards it created can be managed), turns a redemption into a
/// <see cref="ViewerWish"/>, and keeps the points until a match takes the wish in: then the
/// redemption is fulfilled and the chat hears it. An answer it cannot use is refunded at once.
/// Needs the right channel:manage:redemptions.
/// </summary>
public sealed class TwitchRewards : ITwitchEventHandler
{
    private readonly TwitchApi _api;
    private readonly TwitchSettings _settings;
    private readonly ArenaSettings _arena;
    private readonly ViewerWishes _wishes;
    private readonly GameModuleCatalog _games;
    private readonly ArenaOrchestrator? _orchestrator;
    private readonly ILogger<TwitchRewards> _logger;
    private readonly Lock _lock = new();
    private Dictionary<string, RewardKind> _rewards = [];

    public TwitchRewards(TwitchApi api, TwitchSettings settings, ArenaSettings arena, ViewerWishes wishes, GameModuleCatalog games,
        ILogger<TwitchRewards> logger, ArenaOrchestrator? orchestrator = null)
    {
        (_api, _settings, _arena, _wishes, _games, _orchestrator, _logger) = (api, settings, arena, wishes, games, orchestrator, logger);
        _wishes.Granted += OnGrantedAsync;
    }

    public string Type => "channel.channel_points_custom_reward_redemption.add";

    public bool Wanted => _settings.Rewards && _api.Grants(TwitchConnection.RedemptionsScope);

    public JsonObject Condition(string broadcasterId) => new() { ["broadcaster_user_id"] = broadcasterId };

    private bool French => _arena.EffectiveLanguages[0].StartsWith("fr", StringComparison.OrdinalIgnoreCase);

    /// <summary>The rewards as this site wants them: title, cost (0: off), the prompt shown to spectators.</summary>
    public IReadOnlyList<(RewardKind Kind, string Title, int Cost, string Prompt)> Rewards()
    {
        var fr = French;
        var models = ModelNames();
        var roles = _games.Get(_arena.GameType).WishOptions(_arena.EffectiveLanguages[0]).Values.ToList();
        var list = new List<(RewardKind, string, int, string)>
        {
            (RewardKind.Model, fr ? "Une IA dans la prochaine partie" : "An AI in the next game", models.Count > 0 ? _settings.RewardModelCost : 0,
                Prompt(fr ? "Nom d'une IA : " : "Name an AI: ", models)),
            (RewardKind.Role, fr ? "Un rôle dans la prochaine partie" : "A role in the next game", roles.Count > 0 ? _settings.RewardRoleCost : 0,
                Prompt(fr ? "Nom d'un rôle : " : "Name a role: ", roles)),
            (RewardKind.Personality, fr ? "Une personnalité en jeu" : "A personality in the next game", _settings.RewardPersonalityCost,
                Prompt(fr ? "Une personnalité : " : "A personality: ", Personalities.Known.Select(p => PersonalityLabel(p, fr)).ToList())),
            (RewardKind.NewMatch, fr ? "Lancer une nouvelle partie" : "Start a new game", _arena.IsOnDemand ? _settings.RewardNewMatchCost : 0,
                fr ? "Une partie neuve est jouée et diffusée dès que possible, avec les souhaits en attente." : "A new game is played and aired as soon as possible, with the wishes waiting."),
        };
        return list;
    }

    /// <summary>Creates the site's rewards on Twitch, or brings them up to date (cost, prompt, on or off).</summary>
    public async Task PrepareAsync(CancellationToken ct)
    {
        var broadcaster = await _api.BroadcasterIdAsync(ct);
        var existing = (await _api.SendAsync(HttpMethod.Get, $"/channel_points/custom_rewards?broadcaster_id={broadcaster}&only_manageable_rewards=true", null, ct))
            ["data"]?.AsArray().OfType<JsonObject>().ToList() ?? [];
        var ids = new Dictionary<string, RewardKind>();
        foreach (var (kind, title, cost, prompt) in Rewards())
        {
            var found = existing.FirstOrDefault(r => r["title"]?.GetValue<string>() == title);
            var body = new JsonObject
            {
                ["title"] = title,
                ["cost"] = Math.Max(1, cost),
                ["prompt"] = prompt,
                ["is_enabled"] = cost > 0,
                ["is_user_input_required"] = kind != RewardKind.NewMatch,
                ["is_global_cooldown_enabled"] = true,
                ["global_cooldown_seconds"] = kind == RewardKind.NewMatch ? 600 : 60,
            };
            if (found is null && cost <= 0)
                continue;
            var reward = found is null
                ? (await _api.SendAsync(HttpMethod.Post, $"/channel_points/custom_rewards?broadcaster_id={broadcaster}", body, ct))["data"]![0]!
                : (await _api.SendAsync(HttpMethod.Patch,
                    $"/channel_points/custom_rewards?broadcaster_id={broadcaster}&id={found["id"]!.GetValue<string>()}", body, ct))["data"]![0]!;
            ids[reward["id"]!.GetValue<string>()] = kind;
        }
        lock (_lock)
            _rewards = ids;
        _logger.LogInformation("{Count} channel-point reward(s) ready on Twitch.", ids.Count);
    }

    public async Task HandleAsync(JsonObject payload, CancellationToken ct)
    {
        var rewardId = payload["reward"]?["id"]?.GetValue<string>();
        RewardKind kind;
        lock (_lock)
            if (rewardId is null || !_rewards.TryGetValue(rewardId, out kind))
                return;
        var redemption = payload["id"]?.GetValue<string>();
        var name = payload["user_name"]?.GetValue<string>() ?? payload["user_login"]?.GetValue<string>() ?? "?";
        var input = payload["user_input"]?.GetValue<string>() ?? "";

        var (accepted, answer) = await RedeemAsync(kind, input, name, redemption, rewardId!, ct);
        if (!accepted && redemption is not null)
            await SetStatusAsync(rewardId!, [redemption], "CANCELED", ct);
        if (answer is not null)
            await TwitchChat.SayAsync(_api, answer, null, ct);
    }

    /// <summary>Turns a redemption into a wish (or a match): whether it was taken, and what to tell the chat.</summary>
    public async Task<(bool Accepted, string? Answer)> RedeemAsync(RewardKind kind, string input, string name, string? redemption, string rewardId,
        CancellationToken ct = default)
    {
        var fr = French;
        if (kind == RewardKind.NewMatch)
        {
            if (_orchestrator is null)
                return (false, null);
            var result = await _orchestrator.RequestMatchAsync(ct);
            if (!result.Accepted)
                return (false, fr ? $"@{name} pas de nouvelle partie pour l'instant ({result.Message}) : points remboursés."
                    : $"@{name} no new game right now ({result.Message}): points refunded.");
            if (redemption is not null)
                await SetStatusAsync(rewardId, [redemption], "FULFILLED", ct);
            return (true, fr ? $"@{name} lance la partie #{result.Number} : elle sera jouée puis diffusée dès que possible !"
                : $"@{name} starts game #{result.Number}: it airs as soon as it is played!");
        }

        var wish = kind switch
        {
            RewardKind.Model => Unique(input, ModelChoices()) is { } model ? new ViewerWish(WishKind.Model, model.Value, model.Label, name, redemption, rewardId) : null,
            RewardKind.Role => Unique(input, _games.Get(_arena.GameType).WishOptions(_arena.EffectiveLanguages[0]).Select(p => (p.Key, p.Value)).ToList()) is { } role
                ? new ViewerWish(WishKind.Option, role.Value, role.Label, name, redemption, rewardId) : null,
            RewardKind.Personality => Unique(input, Personalities.Known.Select(p => (p, PersonalityLabel(p, fr))).ToList()) is { } personality
                ? new ViewerWish(WishKind.Personality, personality.Value, personality.Label, name, redemption, rewardId) : null,
            _ => null,
        };
        if (wish is null)
        {
            var choices = kind switch
            {
                RewardKind.Model => ModelNames(),
                RewardKind.Role => _games.Get(_arena.GameType).WishOptions(_arena.EffectiveLanguages[0]).Values.ToList(),
                _ => Personalities.Known.Select(p => PersonalityLabel(p, fr)).ToList(),
            };
            return (false, fr ? $"@{name} « {input} » ne correspond à rien : points remboursés. Au choix : {string.Join(", ", choices)}"
                : $"@{name} \"{input}\" matches nothing: points refunded. Choose from: {string.Join(", ", choices)}");
        }
        var ahead = _wishes.Pending.Count;
        if (await _wishes.AddAsync(wish, ct) is not null)
            return (false, fr ? $"@{name} trop de souhaits en attente : points remboursés, réessayez après la prochaine partie."
                : $"@{name} too many wishes waiting: points refunded, try again after the next game.");
        return (true, fr
            ? $"@{name} c'est noté : {wish.Label} dans une prochaine partie{(ahead > 0 ? $" ({ahead} souhait(s) avant le vôtre)" : "")}. Points débités quand la partie le prend."
            : $"@{name} noted: {wish.Label} in a coming game{(ahead > 0 ? $" ({ahead} wish(es) ahead)" : "")}. Points taken when a game takes it.");
    }

    /// <summary>A match took wishes in: their redemptions are fulfilled, and the chat hears who got what.</summary>
    private async Task OnGrantedAsync(GrantedWishes granted)
    {
        if (!Wanted)
            return;
        try
        {
            foreach (var group in granted.Wishes.Where(w => w.RedemptionId is not null && w.RewardId is not null).GroupBy(w => w.RewardId!))
                await SetStatusAsync(group.Key, group.Select(w => w.RedemptionId!).ToList(), "FULFILLED", CancellationToken.None);
            var who = string.Join(", ", granted.Wishes.Select(w => $"{w.Label} (@{w.By})"));
            await TwitchChat.SayAsync(_api, French
                ? $"Partie #{granted.MatchNumber} : souhaits exaucés, {who} !"
                : $"Game #{granted.MatchNumber}: wishes granted, {who}!", null, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Granted wishes of match #{Number} not reported to Twitch.", granted.MatchNumber);
        }
    }

    private async Task SetStatusAsync(string rewardId, IReadOnlyList<string> redemptions, string status, CancellationToken ct)
    {
        var broadcaster = await _api.BroadcasterIdAsync(ct);
        // Twitch takes up to 50 redemptions per call.
        foreach (var chunk in redemptions.Chunk(50))
            await _api.SendAsync(HttpMethod.Patch,
                $"/channel_points/custom_rewards/redemptions?broadcaster_id={broadcaster}&reward_id={rewardId}&{string.Join('&', chunk.Select(id => $"id={Uri.EscapeDataString(id)}"))}",
                new JsonObject { ["status"] = status }, ct);
    }

    /// <summary>The models spectators may ask for: those of the roster that play, by short name.</summary>
    private List<(string Value, string Label)> ModelChoices() => _arena.Roster
        .Where(r => r.Enabled && !r.Model.Equals("random", StringComparison.OrdinalIgnoreCase))
        .Select(r => (r.Model, StreamTitle.Models([r.Model], French)[0]))
        .DistinctBy(m => m.Item2, StringComparer.OrdinalIgnoreCase).ToList();

    private List<string> ModelNames() => ModelChoices().Select(m => m.Label).ToList();

    /// <summary>The one choice the answer names: exactly, or as the only one containing it.</summary>
    public static (string Value, string Label)? Unique(string input, IReadOnlyList<(string Value, string Label)> choices)
    {
        var wanted = TwitchChat.Fold(input);
        if (wanted.Length == 0)
            return null;
        var exact = choices.Where(c => TwitchChat.Fold(c.Label) == wanted || TwitchChat.Fold(c.Value) == wanted).ToList();
        if (exact.Count == 1)
            return exact[0];
        var partial = choices.Where(c => TwitchChat.Fold(c.Label).Contains(wanted) || TwitchChat.Fold(c.Value).Contains(wanted)).ToList();
        return partial.Count == 1 ? partial[0] : null;
    }

    public static string PersonalityLabel(string personality, bool fr) => !fr ? personality : personality switch
    {
        "neutral" => "neutre",
        "aggressive" => "agressif",
        "cautious" => "prudent",
        "deceptive" => "manipulateur",
        "talkative" => "bavard",
        "quiet" => "discret",
        _ => personality,
    };

    /// <summary>Twitch shows 200 characters of a reward's prompt.</summary>
    private static string Prompt(string start, IReadOnlyList<string> choices)
    {
        var text = start + string.Join(", ", choices);
        return text.Length <= 200 ? text : text[..199] + "…";
    }
}
