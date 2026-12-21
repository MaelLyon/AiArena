using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AiArena.Orchestration.Twitch;

/// <summary>Something the channel listens to on Twitch: chat messages, channel-point redemptions...</summary>
public interface ITwitchEventHandler
{
    /// <summary>The EventSub subscription type, such as channel.chat.message.</summary>
    string Type { get; }

    string Version => "1";

    /// <summary>False while off, or while the grant lacks its right: no subscription then.</summary>
    bool Wanted { get; }

    /// <summary>The subscription's condition, for the channel with this id.</summary>
    JsonObject Condition(string broadcasterId);

    Task HandleAsync(JsonObject payload, CancellationToken ct);

    /// <summary>Run before subscribing, on each new session: set up what the events need (rewards...).</summary>
    Task PrepareAsync(CancellationToken ct) => Task.CompletedTask;
}

/// <summary>
/// Listens to the channel's events on Twitch through EventSub over a WebSocket, as the
/// broadcaster: subscribes the wanted handlers once Twitch welcomes the session, hands them
/// each notification, and connects again when the session drops, goes quiet or Twitch asks.
/// Only runs while Twitch is connected and some handler is wanted.
/// </summary>
public sealed class TwitchEventSub(TwitchApi api, IEnumerable<ITwitchEventHandler> handlers, TimeProvider time, ILogger<TwitchEventSub> logger)
    : BackgroundService
{
    public const string Url = "wss://eventsub.wss.twitch.tv/ws";
    private static readonly TimeSpan Idle = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Retry = TimeSpan.FromSeconds(20);

    /// <summary>Connected and subscribed, for the administration.</summary>
    public bool Listening { get; private set; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var failures = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            var wanted = handlers.Where(h => h.Wanted).ToList();
            if (!api.IsConnected || wanted.Count == 0)
            {
                await Task.Delay(Idle, time, stoppingToken);
                continue;
            }
            try
            {
                await ListenAsync(wanted, stoppingToken);
                failures = 0;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                failures++;
                logger.LogWarning(ex, "Twitch EventSub session ended.");
            }
            finally
            {
                Listening = false;
            }
            // Back off when Twitch keeps refusing: never hammer it.
            await Task.Delay(Retry * Math.Min(failures + 1, 15), time, stoppingToken);
        }
    }

    private async Task ListenAsync(IReadOnlyList<ITwitchEventHandler> wanted, CancellationToken ct)
    {
        using var socket = new ClientWebSocket();
        await socket.ConnectAsync(new Uri(Url), ct);
        var keepalive = TimeSpan.FromSeconds(10);
        var byType = wanted.ToDictionary(h => h.Type);
        while (socket.State == WebSocketState.Open)
        {
            // Twitch sends a keepalive at least this often: silence means the session is gone.
            using var quiet = CancellationTokenSource.CreateLinkedTokenSource(ct);
            quiet.CancelAfter(keepalive + TimeSpan.FromSeconds(15));
            JsonObject message;
            try
            {
                message = await ReceiveAsync(socket, quiet.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException("Twitch EventSub went quiet.");
            }

            switch (message["metadata"]?["message_type"]?.GetValue<string>())
            {
                case "session_welcome":
                    var session = message["payload"]!["session"]!;
                    if (session["keepalive_timeout_seconds"]?.GetValue<int>() is { } seconds)
                        keepalive = TimeSpan.FromSeconds(seconds);
                    await SubscribeAsync(session["id"]!.GetValue<string>(), wanted, ct);
                    Listening = true;
                    break;
                case "notification":
                    var payload = message["payload"]!;
                    if (payload["subscription"]?["type"]?.GetValue<string>() is { } type && byType.TryGetValue(type, out var handler)
                        && payload["event"] is JsonObject data)
                        await HandleAsync(handler, data, ct);
                    break;
                case "session_reconnect":
                    // Simplest and safe: a fresh session, subscribed again.
                    logger.LogInformation("Twitch EventSub asks to reconnect.");
                    return;
                case "revocation":
                    logger.LogWarning("Twitch revoked the subscription {Type}.", message["payload"]?["subscription"]?["type"]?.GetValue<string>());
                    break;
            }
            // A handler newly wanted (Twitch connected again with more rights): start over to subscribe it.
            if (handlers.Any(h => h.Wanted && !byType.ContainsKey(h.Type)))
                return;
        }
    }

    private async Task SubscribeAsync(string sessionId, IReadOnlyList<ITwitchEventHandler> wanted, CancellationToken ct)
    {
        var broadcaster = await api.BroadcasterIdAsync(ct);
        foreach (var handler in wanted)
        {
            try
            {
                await handler.PrepareAsync(ct);
                await api.SendAsync(HttpMethod.Post, "/eventsub/subscriptions", new JsonObject
                {
                    ["type"] = handler.Type,
                    ["version"] = handler.Version,
                    ["condition"] = handler.Condition(broadcaster),
                    ["transport"] = new JsonObject { ["method"] = "websocket", ["session_id"] = sessionId },
                }, ct);
                logger.LogInformation("Listening to Twitch {Type}.", handler.Type);
            }
            catch (TwitchException ex)
            {
                logger.LogWarning("Twitch refused {Type}: {Message}", handler.Type, ex.Message);
            }
        }
    }

    private async Task HandleAsync(ITwitchEventHandler handler, JsonObject data, CancellationToken ct)
    {
        try
        {
            await handler.HandleAsync(data, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogError(ex, "Twitch {Type} handler failed.", handler.Type);
        }
    }

    private static async Task<JsonObject> ReceiveAsync(ClientWebSocket socket, CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        using var text = new MemoryStream();
        while (true)
        {
            var result = await socket.ReceiveAsync(buffer, ct);
            if (result.MessageType == WebSocketMessageType.Close)
                throw new WebSocketException($"Twitch closed the session ({socket.CloseStatus} {socket.CloseStatusDescription}).");
            text.Write(buffer, 0, result.Count);
            if (text.Length > 1024 * 1024)
                throw new InvalidDataException("Twitch EventSub message too large.");
            if (result.EndOfMessage)
                break;
        }
        return JsonNode.Parse(Encoding.UTF8.GetString(text.GetBuffer(), 0, (int)text.Length)) as JsonObject
            ?? throw new JsonException("Twitch EventSub sent something else than an object.");
    }
}
