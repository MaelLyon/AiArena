using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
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

    public bool IsComplete =>
        !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret) && !string.IsNullOrWhiteSpace(RefreshToken);
}

/// <summary>
/// Bets as Twitch predictions, paid in channel points. Only an affiliate or partner channel
/// can run them. Tokens stay in memory and are never logged.
/// </summary>
public sealed class TwitchBettingPlatform(
    HttpClient http, TwitchSettings settings, TwitchConnection connection, TimeProvider time, ILogger<TwitchBettingPlatform> logger)
    : IBettingPlatform
{
    private const string Api = "https://api.twitch.tv/helix";
    private const string TokenUrl = "https://id.twitch.tv/oauth2/token";
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(15);

    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private string? _accessToken;
    private DateTimeOffset _expiresAt;
    private string? _broadcasterId;

    public string Name => "Twitch";

    public bool IsConfigured => connection.IsConnected;

    public async Task<OpenBet> OpenAsync(BetProposal proposal, TimeSpan window, CancellationToken ct)
    {
        var broadcaster = await BroadcasterIdAsync(ct);
        // Twitch runs one prediction at a time: one left by a restart would block this one.
        var latest = await SendAsync(HttpMethod.Get, $"/predictions?broadcaster_id={broadcaster}&first=1", null, ct);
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
        var created = (await SendAsync(HttpMethod.Post, "/predictions", body, ct))["data"]![0]!;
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
        var broadcaster = await BroadcasterIdAsync(ct);
        var json = await SendAsync(HttpMethod.Get, $"/predictions?broadcaster_id={broadcaster}&id={Uri.EscapeDataString(bet.Id)}", null, ct);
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
            ["broadcaster_id"] = await BroadcasterIdAsync(ct),
            ["id"] = predictionId,
            ["status"] = status,
        };
        if (winningOutcomeId is not null)
            body["winning_outcome_id"] = winningOutcomeId;
        await SendAsync(HttpMethod.Patch, "/predictions", body, ct);
    }

    /// <summary>The channel of the token: the account that granted it.</summary>
    private async Task<string> BroadcasterIdAsync(CancellationToken ct) =>
        _broadcasterId ??= (await SendAsync(HttpMethod.Get, "/users", null, ct))["data"]![0]!["id"]!.GetValue<string>();

    private async Task<JsonNode> SendAsync(HttpMethod method, string path, JsonObject? body, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            var token = await AccessTokenAsync(forceRefresh: attempt > 0, ct);
            using var request = new HttpRequestMessage(method, Api + path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            request.Headers.Add("Client-Id", settings.ClientId);
            if (body is not null)
                request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(CallTimeout);
            using var response = await http.SendAsync(request, timeout.Token);
            var text = await response.Content.ReadAsStringAsync(timeout.Token);
            if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
                continue;
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"Twitch {method} {path.Split('?')[0]}: {(int)response.StatusCode} {Message(text)}");
            return JsonNode.Parse(text.Length > 0 ? text : "{}")!;
        }
    }

    private async Task<string> AccessTokenAsync(bool forceRefresh, CancellationToken ct)
    {
        await _tokenLock.WaitAsync(ct);
        try
        {
            if (!forceRefresh && _accessToken is not null && time.GetUtcNow() < _expiresAt)
                return _accessToken;
            using var request = new HttpRequestMessage(HttpMethod.Post, TokenUrl)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "refresh_token",
                    ["refresh_token"] = connection.RefreshToken!,
                    ["client_id"] = settings.ClientId!,
                    ["client_secret"] = settings.ClientSecret!,
                }),
            };
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(CallTimeout);
            using var response = await http.SendAsync(request, timeout.Token);
            var text = await response.Content.ReadAsStringAsync(timeout.Token);
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"Twitch token refresh: {(int)response.StatusCode} {Message(text)}");
            var json = JsonNode.Parse(text)!;
            _accessToken = json["access_token"]!.GetValue<string>();
            // Twitch may hand out a new refresh token: kept, so the next refresh (and restart) uses it.
            if (json["refresh_token"]?.GetValue<string>() is { Length: > 0 } fresh && fresh != connection.RefreshToken)
                await connection.SaveAsync(fresh, CancellationToken.None);
            var lifetime = json["expires_in"]?.GetValue<int>() ?? 3600;
            _expiresAt = time.GetUtcNow() + TimeSpan.FromSeconds(Math.Max(60, lifetime - 300));
            return _accessToken;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    /// <summary>Twitch's error message only: its bodies never carry tokens, but stay short anyway.</summary>
    private static string Message(string body)
    {
        try
        {
            if (JsonNode.Parse(body)?["message"]?.GetValue<string>() is { } message)
                return message.Length > 200 ? message[..200] : message;
        }
        catch (JsonException)
        {
        }
        return "";
    }
}
