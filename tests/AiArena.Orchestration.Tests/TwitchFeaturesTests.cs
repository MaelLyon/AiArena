using AiArena.Core.Games;
using AiArena.Orchestration.Betting;
using AiArena.Orchestration.Broadcast;
using AiArena.Orchestration.Twitch;
using AiArena.Games;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AiArena.Orchestration.Tests;

public class TwitchFeaturesTests
{
    private static readonly GameConfiguration Werewolf = new("werewolf", 8, 1, new Dictionary<string, string>());

    private static MatchOnAir Match(bool replay = false, params string[] models) =>
        new(Guid.NewGuid(), 42, "werewolf", Werewolf, "fr", replay, null, models);

    [Fact]
    public async Task The_rights_of_a_grant_are_kept_and_the_missing_ones_named()
    {
        using var arena = new TestArena();
        var settings = new TwitchSettings { ClientId = "id", ClientSecret = "s" };
        TwitchConnection Make() => new(settings, arena.Contexts, arena.Store, new HttpClient(), TimeProvider.System);
        var twitch = Make();
        await twitch.SaveAsync("refresh");
        // A token from before the rights were kept: every feature may try.
        Assert.True(twitch.Grants(TwitchConnection.ClipsScope));
        Assert.Null(twitch.Status.MissingScopes);

        await twitch.SaveScopesAsync([TwitchConnection.Scope, TwitchConnection.BroadcastScope]);
        var restarted = Make();
        await restarted.LoadAsync();

        Assert.True(restarted.Grants(TwitchConnection.BroadcastScope));
        Assert.False(restarted.Grants(TwitchConnection.ReadChatScope));
        Assert.Equal(TwitchConnection.Scopes.Skip(2), restarted.Status.MissingScopes);
    }

    [Fact]
    public void The_title_names_the_match_but_not_the_models_within_twitchs_limit()
    {
        var title = StreamTitle.Compose(null, Match(false, "anthropic:claude-x@high", "openai:gpt-y", "anthropic:claude-x@low", "random"), "fr");
        Assert.Equal("Des IA jouent au Loup-garou 24h/24 · Partie #42 · Pariez vos points !", title);

        Assert.Equal("AIs play Werewolf 24/7 · Game #42 · Rerun · Bet your points!", StreamTitle.Compose(null, Match(true, "openai:gpt-y"), "en"));
        Assert.Equal("#42 gpt-y · Rediffusion", StreamTitle.Compose("#{match} {models}{replay}", Match(true, "openai:gpt-y"), "fr"));

        var crowded = StreamTitle.Compose("Partie #{match} : {models} · Pariez vos points !", Match(false, Enumerable.Range(0, 30).Select(i => $"p:model-with-a-long-name-{i}").ToArray()), "fr");
        Assert.InRange(crowded.Length, 1, StreamTitle.MaxLength);
        Assert.EndsWith("Pariez vos points !", crowded);
    }

    private static (ChatCommands Chat, BettingService Betting, BettorBoard Board, FakeTimeProvider Clock) Chat(TestArena arena, FakeBettingPlatform platform)
    {
        var clock = new FakeTimeProvider();
        var twitch = new TwitchSettings { ClientId = "id", ClientSecret = "s", RedirectUri = "https://arena.test/twitch/callback", ChatCommands = true };
        var connection = new TwitchConnection(twitch, arena.Contexts, arena.Store, new HttpClient(), clock);
        var api = new TwitchApi(new HttpClient(), twitch, connection, clock, NullLogger<TwitchApi>.Instance);
        var board = new BettorBoard(arena.Contexts, arena.Store);
        var betting = new BettingService(GameCatalog.Modules, platform, new BettingSettings { Enabled = true, VideoDelay = TimeSpan.Zero },
            clock, NullLogger<BettingService>.Instance);
        var arenaSettings = TestArena.Defaults();
        arenaSettings.Languages = ["fr"];
        return (new ChatCommands(api, twitch, arenaSettings, betting, board, new ChannelState(), clock, NullLogger<ChatCommands>.Instance),
            betting, board, clock);
    }

    [Fact]
    public async Task The_chat_learns_the_open_prediction_and_where_to_bet()
    {
        using var arena = new TestArena();
        var (chat, betting, _, clock) = Chat(arena, new FakeBettingPlatform());
        var alice = new Chatter("1", "alice", "Alice");

        Assert.StartsWith("Pas de prédiction ouverte", await chat.AnswerAsync("!pari", alice));
        await betting.OnAirAsync(Match(), default);
        // Answered once in a while only.
        Assert.Null(await chat.AnswerAsync("!pari", alice));
        clock.Advance(TimeSpan.FromSeconds(21));
        Assert.Equal("Prédiction en cours : « Qui va gagner la partie ? » (Le village / Les loups-garous). Misez vos points de chaîne dans la prédiction en haut du chat !",
            await chat.AnswerAsync("!pari", alice));
        Assert.Null(await chat.AnswerAsync("bonjour", alice));
        Assert.Null(await chat.AnswerAsync("!inconnue", alice));
        Assert.Contains("https://arena.test", await chat.AnswerAsync("!arena", alice));
        Assert.StartsWith("Aucune partie à l'antenne", await chat.AnswerAsync("!partie", alice));
    }

    [Fact]
    public async Task The_chat_gives_the_leaderboard_and_each_spectators_own_line()
    {
        using var arena = new TestArena();
        var (chat, _, board, _) = Chat(arena, new FakeBettingPlatform());
        await board.SaveAsync("p1", 3, "Village", [
            new("1", "alice", "Alice", "Village", 1000, 3000),
            new("2", "bob", "Bob", "Werewolves", 500, 0),
            new("3", "carl", "Carl", "Village", 100, 300),
        ], DateTime.UtcNow);

        Assert.Equal("Meilleurs parieurs : 1. Alice +2\u202f000 · 2. Carl +200 · 3. Bob -500 · Classement complet : https://arena.test/#/bettors",
            await chat.AnswerAsync("!classement", new Chatter("9", "x", "X")));
        Assert.Equal("@Carl 1 pari(s), 1 gagné(s), +200 pts · 2e au classement", await chat.AnswerAsync("!moi", new Chatter("3", "carl", "Carl")));
        Assert.StartsWith("@Bob 1 pari(s), 0 gagné(s), -500 pts · 3e", await chat.AnswerAsync("!moi", new Chatter("2", "bob", "Bob")));
        Assert.StartsWith("@Zoé pas encore au classement", await chat.AnswerAsync("!moi", new Chatter("7", "zoe", "Zoé")));
    }

    [Theory]
    [InlineData(0, 0, 10)]
    [InlineData(37, 0, 50)]
    [InlineData(50, 0, 75)]
    [InlineData(37, 42, 42)]
    [InlineData(43, 42, 50)]
    [InlineData(12000, 0, 20000)]
    public void The_followers_goal_is_the_next_round_number_unless_set(int total, int configured, int goal) =>
        Assert.Equal(goal, TwitchFollowers.Goal(total, configured));

    [Fact]
    public async Task A_new_follower_is_counted_and_thanked_once()
    {
        using var arena = new TestArena();
        var twitch = new TwitchSettings { Followers = true };
        var followers = new TwitchFollowers(new TwitchApi(new HttpClient(), twitch,
            new TwitchConnection(twitch, arena.Contexts, arena.Store, new HttpClient(), TimeProvider.System), TimeProvider.System,
            NullLogger<TwitchApi>.Instance), twitch, TimeProvider.System, NullLogger<TwitchFollowers>.Instance);
        var follow = new System.Text.Json.Nodes.JsonObject { ["user_id"] = "7", ["user_login"] = "zoe", ["user_name"] = "Zoé" };

        await followers.HandleAsync(follow, default);
        await followers.HandleAsync((System.Text.Json.Nodes.JsonObject)follow.DeepClone(), default);

        var info = followers.Info();
        Assert.Equal(1, info.Total);
        Assert.Equal("Zoé", Assert.Single(info.Recent).Name);
    }
}
