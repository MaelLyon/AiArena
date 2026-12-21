using System.Text.Json.Nodes;
using AiArena.Core.Games;
using Microsoft.Extensions.Logging;

namespace AiArena.Orchestration.Betting;

/// <summary>
/// Credentials of the channel's Twitch application, from the environment only
/// (Twitch__ClientId, Twitch__ClientSecret, Twitch__RedirectUri). The broadcaster's refresh token,
/// granted with the scope channel:manage:predictions, comes from the administration's "Connect
/// Twitch" (kept in the database) or from Twitch__RefreshToken.
/// </summary>
public sealed class TwitchSettings
{
    public const string Section = "Twitch";

    public string? ClientId { get; set; }
    public string? ClientSecret { get; set; }
    public string? RefreshToken { get; set; }

    /// <summary>Where Twitch sends the broadcaster back: https://DOMAIN/twitch/callback, as registered on dev.twitch.tv.</summary>
    public string? RedirectUri { get; set; }

    /// <summary>The stream's title follows the match on air (right channel:manage:broadcast).</summary>
    public bool AutoTitle { get; set; }

    /// <summary>
    /// The title, with {match} (its number), {models} (who plays) and {replay} (" · Rediffusion" on a
    /// rerun) replaced; empty: a built-in one in the channel's language. Twitch keeps 140 characters.
    /// </summary>
    public string? Title { get; set; }

    /// <summary>The channel answers chat commands (!pari, !classement, !moi...): rights user:read:chat and user:write:chat.</summary>
    public bool ChatCommands { get; set; }

    /// <summary>
    /// Channel-point rewards that shape coming matches (right channel:manage:redemptions): an AI,
    /// a role, a personality; and a new match, only in on-demand mode and when its cost is set.
    /// A cost of 0 turns a reward off.
    /// </summary>
    public bool Rewards { get; set; }

    public int RewardModelCost { get; set; } = 1500;
    public int RewardRoleCost { get; set; } = 1000;
    public int RewardPersonalityCost { get; set; } = 800;

    /// <summary>Starts a match, paid from the arena's budget: off (0) unless the administrator sets a cost.</summary>
    public int RewardNewMatchCost { get; set; }

    /// <summary>Clips the stream at the highlights of a match (right clips:edit), and gives them in the chat.</summary>
    public bool Clips { get; set; }

    /// <summary>Clips of deaths per match, at least <see cref="ClipGap"/> apart; the end of the match is clipped too.</summary>
    public int ClipsPerMatch { get; set; } = 2;

    public TimeSpan ClipGap { get; set; } = TimeSpan.FromMinutes(4);

    /// <summary>The stream thanks new followers and shows a goal (right moderator:read:followers).</summary>
    public bool Followers { get; set; }

    /// <summary>The followers goal on the stream; 0 or reached: the next round number.</summary>
    public int FollowGoal { get; set; }

    /// <summary>The public site, for links given in the chat: from RedirectUri when not set.</summary>
    public string? SiteUrl { get; set; }

    public string? Site => !string.IsNullOrWhiteSpace(SiteUrl) ? SiteUrl.TrimEnd('/')
        : Uri.TryCreate(RedirectUri, UriKind.Absolute, out var uri) ? $"{uri.Scheme}://{uri.Authority}" : null;

    public bool IsComplete =>
        !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret) && !string.IsNullOrWhiteSpace(RefreshToken);
}

/// <summary>
/// Bets as Twitch predictions, paid in channel points. Only an affiliate or partner channel
/// can run them.
/// </summary>
public sealed class TwitchBettingPlatform(Twitch.TwitchApi api, ILogger<TwitchBettingPlatform> logger) : IBettingPlatform
{
    public string Name => "Twitch";

    public bool IsConfigured => api.IsConnected;

    public async Task<OpenBet> OpenAsync(BetProposal proposal, TimeSpan window, CancellationToken ct)
    {
        var broadcaster = await api.BroadcasterIdAsync(ct);
        // Twitch runs one prediction at a time: one left by a restart would block this one.
        var latest = await api.SendAsync(HttpMethod.Get, $"/predictions?broadcaster_id={broadcaster}&first=1", null, ct);
        if (latest["data"]?.AsArray().FirstOrDefault() is JsonObject previous
            && previous["status"]?.GetValue<string>() is "ACTIVE" or "LOCKED")
        {
            logger.LogWarning("Leftover Twitch prediction found: refunded.");
            await EndAsync(previous["id"]!.GetValue<string>(), "CANCELED", null, ct);
        }

        var seconds = (int)Math.Clamp(window.TotalSeconds, 30, 1800);
        var body = new JsonObject
        {
            ["broadcaster_id"] = broadcaster,
            ["title"] = proposal.Title,
            ["outcomes"] = new JsonArray(proposal.Outcomes.Select(o => (JsonNode)new JsonObject { ["title"] = o.Label }).ToArray()),
            ["prediction_window"] = seconds,
        };
        var created = (await api.SendAsync(HttpMethod.Post, "/predictions", body, ct))["data"]![0]!;
        var outcomes = created["outcomes"]!.AsArray();
        if (outcomes.Count != proposal.Outcomes.Count)
            throw new InvalidOperationException("Twitch returned a different number of answers.");
        // Twitch keeps the order of the answers.
        var ids = proposal.Outcomes.Select((o, i) => (o.Id, Twitch: outcomes[i]!["id"]!.GetValue<string>()))
            .ToDictionary(p => p.Id, p => p.Twitch);
        return new OpenBet(created["id"]!.GetValue<string>(), ids);
    }

    public Task ResolveAsync(OpenBet bet, string outcomeId, CancellationToken ct) =>
        EndAsync(bet.Id, "RESOLVED", bet.OutcomeIds[outcomeId], ct);

    public Task CancelAsync(OpenBet bet, CancellationToken ct) => EndAsync(bet.Id, "CANCELED", null, ct);

    /// <summary>
    /// Get Predictions names, for each answer, the ten spectators who bet the most on it
    /// (top_predictors), with the points they used and won: the rest stay unknown without
    /// their own sign-in. Needs no scope beyond channel:manage:predictions.
    /// </summary>
    public async Task<IReadOnlyList<BetPredictor>> PredictorsAsync(OpenBet bet, CancellationToken ct)
    {
        var broadcaster = await api.BroadcasterIdAsync(ct);
        var json = await api.SendAsync(HttpMethod.Get, $"/predictions?broadcaster_id={broadcaster}&id={Uri.EscapeDataString(bet.Id)}", null, ct);
        return Predictors(json, bet);
    }

    /// <summary>The bettors in a Get Predictions answer, with the game's answer ids.</summary>
    public static IReadOnlyList<BetPredictor> Predictors(JsonNode json, OpenBet bet)
    {
        var ours = bet.OutcomeIds.ToDictionary(p => p.Value, p => p.Key);
        if (json["data"]?.AsArray().FirstOrDefault(p => p?["id"]?.GetValue<string>() == bet.Id) is not JsonObject prediction)
            return [];
        var predictors = new List<BetPredictor>();
        foreach (var outcome in prediction["outcomes"]?.AsArray() ?? [])
        {
            if (outcome?["id"]?.GetValue<string>() is not { } twitchId || !ours.TryGetValue(twitchId, out var outcomeId))
                continue;
            foreach (var p in outcome["top_predictors"]?.AsArray() ?? [])
            {
                if (p?["user_id"]?.GetValue<string>() is not { Length: > 0 } userId)
                    continue;
                predictors.Add(new BetPredictor(userId, p["user_login"]?.GetValue<string>() ?? "", p["user_name"]?.GetValue<string>() ?? "",
                    outcomeId, Points(p["channel_points_used"]), Points(p["channel_points_won"])));
            }
        }
        return predictors;
    }

    private static long Points(JsonNode? node) => node is JsonValue value && value.TryGetValue<long>(out var points) ? points : 0;

    private async Task EndAsync(string predictionId, string status, string? winningOutcomeId, CancellationToken ct)
    {
        var body = new JsonObject
        {
            ["broadcaster_id"] = await api.BroadcasterIdAsync(ct),
            ["id"] = predictionId,
            ["status"] = status,
        };
        if (winningOutcomeId is not null)
            body["winning_outcome_id"] = winningOutcomeId;
        await api.SendAsync(HttpMethod.Patch, "/predictions", body, ct);
    }

}
