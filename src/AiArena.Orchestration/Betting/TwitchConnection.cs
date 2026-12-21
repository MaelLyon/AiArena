using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using AiArena.Orchestration.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AiArena.Orchestration.Betting;

/// <summary>Whether the channel's Twitch account is connected, for the administration.</summary>
/// <param name="MissingScopes">Rights the site asks for that the grant lacks: connect Twitch again to give them.</param>
public sealed record TwitchStatus(bool ClientConfigured, bool RedirectConfigured, bool Connected, string? Login,
    IReadOnlyList<string>? MissingScopes = null);

/// <summary>
/// The broadcaster's Twitch grant: the refresh token of the account that allowed the
/// application to run predictions. An administrator connects the account from the
/// administration (OAuth authorization code); the token is then kept in the database, where it
/// is also replaced when Twitch hands out a new one, and wins over Twitch__RefreshToken.
/// Tokens are never logged nor sent to a browser.
/// </summary>
public sealed class TwitchConnection(
    TwitchSettings settings, IDbContextFactory<ArenaDbContext> contexts, MatchStore store, HttpClient http, TimeProvider time)
{
    /// <summary>The right bets need: without it, connecting fails.</summary>
    public const string Scope = "channel:manage:predictions";

    /// <summary>Changing the stream's title.</summary>
    public const string BroadcastScope = "channel:manage:broadcast";
    public const string ReadChatScope = "user:read:chat";
    public const string WriteChatScope = "user:write:chat";

    /// <summary>Creating the channel-point rewards, reading and settling what spectators redeem.</summary>
    public const string RedemptionsScope = "channel:manage:redemptions";
    public const string ClipsScope = "clips:edit";

    /// <summary>The followers: their number and the new ones, thanked on the stream.</summary>
    public const string FollowersScope = "moderator:read:followers";

    /// <summary>The channel's schedule on Twitch: the announced live slots.</summary>
    public const string ScheduleScope = "channel:manage:schedule";

    /// <summary>Every right asked for; each feature runs once its own is granted.</summary>
    public static readonly IReadOnlyList<string> Scopes =
        [Scope, BroadcastScope, ReadChatScope, WriteChatScope, RedemptionsScope, ClipsScope, FollowersScope, ScheduleScope];

    private const string SettingKey = "twitch-refresh-token";
    private const string ScopesKey = "twitch-scopes";
    private const string AuthorizeUrl = "https://id.twitch.tv/oauth2/authorize";
    private const string TokenUrl = "https://id.twitch.tv/oauth2/token";
    private static readonly TimeSpan StateLifetime = TimeSpan.FromMinutes(10);

    private readonly Lock _lock = new();
    private readonly Dictionary<string, DateTimeOffset> _states = [];
    private string? _refreshToken = string.IsNullOrWhiteSpace(settings.RefreshToken) ? null : settings.RefreshToken;
    private string? _login;
    // Null: unknown (a token from the configuration): every feature tries, Twitch says no if it must.
    private IReadOnlySet<string>? _granted;

    public bool HasClient => !string.IsNullOrWhiteSpace(settings.ClientId) && !string.IsNullOrWhiteSpace(settings.ClientSecret);

    public bool IsConnected => HasClient && _refreshToken is not null;

    public string? RefreshToken => _refreshToken;

    public TwitchStatus Status => new(HasClient, !string.IsNullOrWhiteSpace(settings.RedirectUri), IsConnected, _login,
        IsConnected && _granted is { } granted ? Scopes.Where(s => !granted.Contains(s)).ToList() : null);

    /// <summary>Whether the grant has this right (assumed when unknown).</summary>
    public bool Grants(string scope) => IsConnected && (_granted?.Contains(scope) ?? true);

    /// <summary>The rights Twitch reported with a token: kept, so features know what they may do.</summary>
    public async Task SaveScopesAsync(IEnumerable<string> scopes, CancellationToken ct = default)
    {
        var granted = scopes.ToHashSet(StringComparer.Ordinal);
        if (_granted is { } known && known.SetEquals(granted))
            return;
        _granted = granted;
        await SaveSettingAsync(ScopesKey, string.Join(' ', granted.Order(StringComparer.Ordinal)), ct);
    }

    /// <summary>Takes the token saved in the database, if any: it is newer than the configured one.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        await store.EnsureCreatedAsync(ct);
        await using var db = await contexts.CreateDbContextAsync(ct);
        if (await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == SettingKey, ct) is { Value.Length: > 0 } saved)
            _refreshToken = saved.Value;
        if (await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == ScopesKey, ct) is { } scopes)
            _granted = scopes.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Keeps a new refresh token, in memory and in the database.</summary>
    public async Task SaveAsync(string refreshToken, CancellationToken ct = default)
    {
        _refreshToken = refreshToken;
        await SaveSettingAsync(SettingKey, refreshToken, ct);
    }

    private async Task SaveSettingAsync(string key, string value, CancellationToken ct)
    {
        await store.EnsureCreatedAsync(ct);
        await using var db = await contexts.CreateDbContextAsync(ct);
        var saved = await db.Settings.FirstOrDefaultAsync(s => s.Key == key, ct);
        if (saved is null)
            db.Settings.Add(saved = new SettingEntity { Key = key });
        saved.Value = value;
        saved.UpdatedAt = time.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The Twitch page where the broadcaster allows the application, or why it cannot open.</summary>
    public (string? Url, string? Error) StartAuthorization()
    {
        if (!HasClient)
            return (null, "TWITCH_CLIENT_ID et TWITCH_CLIENT_SECRET manquent dans deploy/.env.");
        if (string.IsNullOrWhiteSpace(settings.RedirectUri))
            return (null, "TWITCH_REDIRECT_URI manque dans deploy/.env.");
        var state = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        lock (_lock)
        {
            var now = time.GetUtcNow();
            foreach (var old in _states.Where(s => s.Value < now).Select(s => s.Key).ToList())
                _states.Remove(old);
            _states[state] = now + StateLifetime;
        }
        var query = string.Join("&",
            $"response_type=code",
            $"client_id={Uri.EscapeDataString(settings.ClientId!)}",
            $"redirect_uri={Uri.EscapeDataString(settings.RedirectUri!)}",
            $"scope={Uri.EscapeDataString(string.Join(' ', Scopes))}",
            $"state={state}",
            "force_verify=true");
        return ($"{AuthorizeUrl}?{query}", null);
    }

    /// <summary>Twitch sent the broadcaster back with a code: trades it for the tokens. Returns why it failed, or null.</summary>
    public async Task<string?> CompleteAsync(string? code, string? state, CancellationToken ct)
    {
        lock (_lock)
        {
            if (state is null || !_states.Remove(state, out var expires) || expires < time.GetUtcNow())
                return "Demande expirée ou inconnue : recommencez depuis l'administration.";
        }
        if (string.IsNullOrEmpty(code))
            return "Twitch n'a pas donné d'autorisation.";

        using var request = new HttpRequestMessage(HttpMethod.Post, TokenUrl)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["redirect_uri"] = settings.RedirectUri!,
                ["client_id"] = settings.ClientId!,
                ["client_secret"] = settings.ClientSecret!,
            }),
        };
        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
            return $"Twitch a refusé l'autorisation ({(int)response.StatusCode}).";
        var json = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))!;
        if (json["refresh_token"]?.GetValue<string>() is not { Length: > 0 } refresh)
            return "Twitch n'a pas renvoyé de jeton.";
        var scopes = json["scope"]?.AsArray().Select(s => s?.GetValue<string>()).ToList() ?? [];
        if (!scopes.Contains(Scope))
            return $"Le droit {Scope} n'a pas été accordé.";

        await SaveAsync(refresh, ct);
        await SaveScopesAsync(scopes.OfType<string>(), ct);
        _login = await LoginAsync(json["access_token"]!.GetValue<string>(), ct);
        return null;
    }

    private async Task<string?> LoginAsync(string accessToken, CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.twitch.tv/helix/users");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            request.Headers.Add("Client-Id", settings.ClientId);
            using var response = await http.SendAsync(request, ct);
            return response.IsSuccessStatusCode
                ? JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))?["data"]?[0]?["login"]?.GetValue<string>()
                : null;
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }
}
