using AiArena.Core.Games;
using AiArena.Orchestration.Betting;
using AiArena.Orchestration.Broadcast;
using AiArena.Orchestration.Twitch;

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
    public void The_title_names_the_match_and_its_models_within_twitchs_limit()
    {
        var title = StreamTitle.Compose(null, Match(false, "anthropic:claude-x@high", "openai:gpt-y", "anthropic:claude-x@low", "random"), "fr");
        Assert.Equal("Des IA jouent au Loup-garou 24h/24 · Partie #42 : claude-x, gpt-y, IA simulées · Pariez vos points !", title);

        Assert.Contains("Game #42 · Rerun: ", StreamTitle.Compose(null, Match(true, "openai:gpt-y"), "en"));
        Assert.Equal("#42 gpt-y · Rediffusion", StreamTitle.Compose("#{match} {models}{replay}", Match(true, "openai:gpt-y"), "fr"));

        var crowded = StreamTitle.Compose(null, Match(false, Enumerable.Range(0, 30).Select(i => $"p:model-with-a-long-name-{i}").ToArray()), "fr");
        Assert.InRange(crowded.Length, 1, StreamTitle.MaxLength);
        Assert.EndsWith("Pariez vos points !", crowded);
    }
}
