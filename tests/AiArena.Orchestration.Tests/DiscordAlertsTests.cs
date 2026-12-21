using System.Net;
using AiArena.Core.Games;
using AiArena.Orchestration.Betting;
using AiArena.Orchestration.Broadcast;
using AiArena.Orchestration.Twitch;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AiArena.Orchestration.Tests;

internal sealed class RecordingHandler : HttpMessageHandler
{
    public List<(string Url, string Body)> Posts { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
        lock (Posts)
            Posts.Add((request.RequestUri!.ToString(), body));
        return new HttpResponseMessage(HttpStatusCode.NoContent);
    }
}

public class DiscordAlertsTests
{
    private static MatchOnAir Match(long number, bool replay = false) =>
        new(Guid.NewGuid(), number, "werewolf", new GameConfiguration("werewolf", 6, 1), "fr", replay, null, ["openai:gpt-x", "random"]);

    [Fact]
    public async Task A_new_match_on_air_alerts_discord_once_per_session_and_never_for_a_rerun()
    {
        using var arena = new TestArena();
        var handler = new RecordingHandler();
        var clock = new FakeTimeProvider();
        var twitch = new TwitchSettings();
        var api = new TwitchApi(new HttpClient(), twitch, new TwitchConnection(twitch, arena.Contexts, arena.Store, new HttpClient(), clock), clock,
            NullLogger<TwitchApi>.Instance);
        var settings = TestArena.Defaults();
        settings.Languages = ["fr"];
        var alerts = new DiscordAlerts(new HttpClient(handler),
            new AlertSettings { DiscordWebhookUrl = "https://discord.test/hook", WatchUrl = "https://twitch.tv/arena" }, api, settings, clock,
            NullLogger<DiscordAlerts>.Instance);

        await alerts.OnAirAsync(Match(1, replay: true), default);
        await alerts.OnAirAsync(Match(2), default);
        await alerts.OnAirAsync(Match(3), default);
        clock.Advance(TimeSpan.FromMinutes(46));
        await alerts.OnAirAsync(Match(4), default);
        for (var i = 0; i < 100 && handler.Posts.Count < 2; i++)
            await Task.Delay(10);

        Assert.Equal(2, handler.Posts.Count);
        Assert.All(handler.Posts, p => Assert.Equal("https://discord.test/hook", p.Url));
        var first = System.Text.Json.Nodes.JsonNode.Parse(handler.Posts[0].Body)!;
        Assert.Equal("🔴 **Partie neuve en direct** : partie #2, gpt-x, IA simulées. Venez parier vos points !\nhttps://twitch.tv/arena",
            first["content"]!.GetValue<string>());
        Assert.Empty(first["allowed_mentions"]!["parse"]!.AsArray());
        Assert.Contains("partie #4", System.Text.Json.Nodes.JsonNode.Parse(handler.Posts[1].Body)!["content"]!.GetValue<string>());
    }
}
