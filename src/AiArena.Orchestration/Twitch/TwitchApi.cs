using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AiArena.Orchestration.Betting;
using Microsoft.Extensions.Logging;

namespace AiArena.Orchestration.Twitch;

/// <summary>
/// Calls to Twitch's Helix API as the channel's broadcaster: the token is refreshed from the
/// grant kept by <see cref="TwitchConnection"/>. Shared by the bets, the stream title, the chat,
/// the rewards and the clips. Tokens stay in memory and are never logged.
/// </summary>
public sealed class TwitchApi(HttpClient http, TwitchSettings settings, TwitchConnection connection, TimeProvider time, ILogger<TwitchApi> logger)
{
    public const string Helix = "https://api.twitch.tv/helix";
    private const string TokenUrl = "https://id.twitch.tv/oauth2/token";
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(15);

    private readonly SemaphoreSlim _tokenLock = new(1, 1);
    private string? _accessToken;
    private string? _tokenOf;
    private DateTimeOffset _expiresAt;
    private string? _broadcasterId;
    private string? _broadcasterLogin;

    public bool IsConnected => connection.IsConnected;

    public string? ClientId => settings.ClientId;

    /// <summary>Whether the grant allows this right: a feature without it stays off.</summary>
    public bool Grants(string scope) => connection.Grants(scope);

    /// <summary>The channel of the token: the account that granted it.</summary>
    public async Task<string> BroadcasterIdAsync(CancellationToken ct)
    {
        if (_broadcasterId is null)
        {
            var user = (await SendAsync(HttpMethod.Get, "/users", null, ct))["data"]![0]!;
            _broadcasterLogin = user["login"]?.GetValue<string>();
            _broadcasterId = user["id"]!.GetValue<string>();
        }
        return _broadcasterId;
    }

    /// <summary>The channel's login (its address on twitch.tv), once known.</summary>
    public async Task<string?> BroadcasterLoginAsync(CancellationToken ct)
    {
        await BroadcasterIdAsync(ct);
        return _broadcasterLogin;
    }

    public async Task<JsonNode> SendAsync(HttpMethod method, string path, JsonObject? body, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            var token = await AccessTokenAsync(forceRefresh: attempt > 0, ct);
            using var request = new HttpRequestMessage(method, Helix + path);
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
                throw new TwitchException((int)response.StatusCode, $"Twitch {method} {path.Split('?')[0]}: {(int)response.StatusCode} {Message(text)}");
            return JsonNode.Parse(text.Length > 0 ? text : "{}")!;
        }
    }

    /// <summary>A valid access token of the broadcaster (EventSub subscriptions need it).</summary>
    public async Task<string> AccessTokenAsync(bool forceRefresh, CancellationToken ct)
    {
        await _tokenLock.WaitAsync(ct);
        try
        {
            // A new grant (the administrator connected again) drops the token of the old one.
            if (!forceRefresh && _accessToken is not null && _tokenOf == connection.RefreshToken && time.GetUtcNow() < _expiresAt)
                return _accessToken;
            var refresh = connection.RefreshToken ?? throw new InvalidOperationException("Twitch is not connected.");
            using var request = new HttpRequestMessage(HttpMethod.Post, TokenUrl)
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "refresh_token",
                    ["refresh_token"] = refresh,
                    ["client_id"] = settings.ClientId!,
                    ["client_secret"] = settings.ClientSecret!,
                }),
            };
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(CallTimeout);
            using var response = await http.SendAsync(request, timeout.Token);
            var text = await response.Content.ReadAsStringAsync(timeout.Token);
            if (!response.IsSuccessStatusCode)
                throw new TwitchException((int)response.StatusCode, $"Twitch token refresh: {(int)response.StatusCode} {Message(text)}");
            var json = JsonNode.Parse(text)!;
            _accessToken = json["access_token"]!.GetValue<string>();
            // Twitch may hand out a new refresh token: kept, so the next refresh (and restart) uses it.
            if (json["refresh_token"]?.GetValue<string>() is { Length: > 0 } fresh && fresh != refresh)
                await connection.SaveAsync(fresh, CancellationToken.None);
            _tokenOf = connection.RefreshToken;
            if (json["scope"] is JsonArray scopes)
                await connection.SaveScopesAsync(scopes.Select(s => s?.GetValue<string>()).OfType<string>(), CancellationToken.None);
            var lifetime = json["expires_in"]?.GetValue<int>() ?? 3600;
            _expiresAt = time.GetUtcNow() + TimeSpan.FromSeconds(Math.Max(60, lifetime - 300));
            if (_broadcasterId is not null && _tokenOf != refresh)
                logger.LogInformation("Twitch grant renewed.");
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

/// <summary>A refused Twitch call, with its HTTP status.</summary>
public sealed class TwitchException(int status, string message) : HttpRequestException(message)
{
    public int Status { get; } = status;
}
