using System.Net;
using System.Text;
using AiArena.Games;
using AiArena.Orchestration.Betting;
using AiArena.Orchestration.Broadcast;
using AiArena.Orchestration.Persistence;
using AiArena.Orchestration.Twitch;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AiArena.Orchestration.Tests;

/// <summary>Twitch as a test needs it: a token, the channel, clips, the chat.</summary>
internal sealed class FakeTwitch : HttpMessageHandler
{
    public List<string> Calls { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var path = request.RequestUri!.AbsolutePath;
        lock (Calls)
            Calls.Add($"{request.Method} {path}");
        var body = path switch
        {
            "/oauth2/token" => """{"access_token":"a","expires_in":3600,"scope":["clips:edit","user:write:chat"]}""",
            "/helix/users" => """{"data":[{"id":"42","login":"arena"}]}""",
            "/helix/clips" => $$"""{"data":[{"id":"Clip{{Calls.Count}}","edit_url":"https://x"}]}""",
            _ => "{}",
        };
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }
}

public class TwitchClipsTests
{
    [Fact]
    public async Task Highlights_are_clipped_when_the_video_shows_them_a_few_per_match_and_the_end_always()
    {
        using var arena = new TestArena();
        Assert.Equal(CycleOutcome.Completed, await arena.Orchestrator().RunCycleAsync());
        var entity = (await arena.Store.ListAsync(MatchStatus.Completed, 1, newestFirst: true))[0];
        var record = (await arena.Store.LoadRecordAsync(entity.Id))!;
        var items = TimelineBuilder.Build(entity, record, arena.Registry.Get(entity.GameType)).Items;
        var match = new MatchOnAir(entity.Id, entity.Number, entity.GameType, record.Configuration, "fr", false);

        var clock = new FakeTimeProvider();
        var fake = new FakeTwitch();
        var http = new HttpClient(fake);
        var twitch = new TwitchSettings { ClientId = "id", ClientSecret = "s", Clips = true, ClipsPerMatch = 1 };
        var connection = new TwitchConnection(twitch, arena.Contexts, arena.Store, http, clock);
        await connection.SaveAsync("refresh");
        var clips = new TwitchClips(new TwitchApi(http, twitch, connection, clock, NullLogger<TwitchApi>.Instance), twitch,
            new BettingSettings { VideoDelay = TimeSpan.FromSeconds(10) }, GameCatalog.Modules, clock, NullLogger<TwitchClips>.Instance,
            arena.Contexts, arena.Store);

        await clips.OnAirAsync(match, default);
        for (var aired = 1; aired <= items.Count; aired++)
            await clips.AiredAsync(match, new OnAirProgress(items, aired, _ => TimeSpan.Zero), default);
        // Nothing before the video shows it.
        clock.Advance(TimeSpan.FromSeconds(15));
        Assert.DoesNotContain("POST /helix/clips", fake.Calls);
        clock.Advance(TimeSpan.FromSeconds(2));

        IReadOnlyList<ClipInfo> made = [];
        for (var i = 0; i < 100 && made.Count < 2; i++)
        {
            await Task.Delay(20);
            made = await clips.RecentAsync(10);
        }
        // One death (the limit) and the end of the match.
        Assert.Equal(2, made.Count);
        Assert.Contains(made, c => c.Title.EndsWith("l'emportent !") || c.Title.EndsWith("l'emporte !"));
        Assert.All(made, c => Assert.StartsWith("https://clips.twitch.tv/Clip", c.Url));
        for (var i = 0; i < 100 && fake.Calls.Count(c => c == "POST /helix/chat/messages") < 2; i++)
            await Task.Delay(20);
        Assert.Equal(2, fake.Calls.Count(c => c == "POST /helix/chat/messages"));

        // Meanwhile a model picked the match's moments, under other titles than the rules'.
        var death = record.Events.First(e => e.Type is "player_eliminated" or "player_killed");
        await using (var db = await arena.Contexts.CreateDbContextAsync())
        {
            db.Curations.Add(new MatchCurationEntity
            {
                MatchId = match.MatchId, Model = "test", CreatedAt = DateTime.UtcNow,
                Json = System.Text.Json.JsonSerializer.Serialize(new[] { new AiArena.Orchestration.Highlights.CuratedMoment(death.Sequence, "Un tout autre titre", "c") }),
            });
            await db.SaveChangesAsync();
        }

        // A rerun of the same match: it was clipped already, whatever its moments are called now.
        var rerun = match with { IsReplay = true };
        await clips.OnAirAsync(rerun, default);
        for (var aired = 1; aired <= items.Count; aired++)
            await clips.AiredAsync(rerun, new OnAirProgress(items, aired, _ => TimeSpan.Zero), default);
        clock.Advance(TimeSpan.FromMinutes(10));
        await Task.Delay(300);
        Assert.Equal(2, fake.Calls.Count(c => c == "POST /helix/clips"));
        Assert.Equal(2, (await clips.RecentAsync(10)).Count);
    }
}
