using System.Text.Json.Nodes;
using AiArena.Orchestration.Betting;
using Microsoft.Extensions.Logging;

namespace AiArena.Orchestration.Twitch;

public sealed record NewFollower(string Name, DateTime At);

/// <param name="Total">Followers of the channel; null until Twitch told.</param>
/// <param name="Goal">The next goal shown on the stream.</param>
public sealed record FollowersInfo(int? Total, int Goal, IReadOnlyList<NewFollower> Recent);

/// <summary>
/// The channel's followers, for the stream: how many (with a goal to reach) and the newest,
/// thanked in the ticker. Counted from Twitch when the session starts, then each new follow
/// arrives through EventSub (right moderator:read:followers).
/// </summary>
public sealed class TwitchFollowers(TwitchApi api, TwitchSettings settings, TimeProvider time, ILogger<TwitchFollowers> logger) : ITwitchEventHandler
{
    private const int Kept = 10;
    private static readonly int[] Goals = [10, 25, 50, 75, 100, 150, 200, 250, 300, 400, 500, 750, 1000, 1500, 2000, 2500, 5000, 7500, 10000];

    private readonly Lock _lock = new();
    private readonly List<NewFollower> _recent = [];
    private readonly HashSet<string> _seen = [];
    private int? _total;

    public string Type => "channel.follow";

    public string Version => "2";

    public bool Wanted => settings.Followers && api.Grants(TwitchConnection.FollowersScope);

    public JsonObject Condition(string broadcasterId) => new() { ["broadcaster_user_id"] = broadcasterId, ["moderator_user_id"] = broadcasterId };

    public FollowersInfo Info()
    {
        lock (_lock)
            return new(_total, Goal(_total ?? 0, settings.FollowGoal), _recent.AsEnumerable().Reverse().ToList());
    }

    /// <summary>The goal: the configured one while ahead, else the next round number.</summary>
    public static int Goal(int total, int configured) =>
        configured > total ? configured : Goals.FirstOrDefault(g => g > total) is var next && next > 0 ? next : (total / 10000 + 1) * 10000;

    public async Task PrepareAsync(CancellationToken ct)
    {
        try
        {
            var broadcaster = await api.BroadcasterIdAsync(ct);
            var json = await api.SendAsync(HttpMethod.Get, $"/channels/followers?broadcaster_id={broadcaster}&first=1", null, ct);
            lock (_lock)
                _total = json["total"]?.GetValue<int>();
        }
        catch (TwitchException ex)
        {
            logger.LogWarning("Followers not counted: {Message}", ex.Message);
        }
    }

    public Task HandleAsync(JsonObject payload, CancellationToken ct)
    {
        var id = payload["user_id"]?.GetValue<string>() ?? "";
        var name = payload["user_name"]?.GetValue<string>() ?? payload["user_login"]?.GetValue<string>() ?? "";
        if (name.Length == 0)
            return Task.CompletedTask;
        lock (_lock)
        {
            // Twitch may send a follow twice; someone following again is thanked once.
            if (!_seen.Add(id))
                return Task.CompletedTask;
            _total = (_total ?? 0) + 1;
            _recent.Add(new NewFollower(name, time.GetUtcNow().UtcDateTime));
            if (_recent.Count > Kept)
                _recent.RemoveAt(0);
        }
        return Task.CompletedTask;
    }
}
