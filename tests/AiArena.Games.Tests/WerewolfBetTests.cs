using AiArena.Core.Games;
using AiArena.Games.Werewolf;

namespace AiArena.Games.Tests;

public class WerewolfBetTests
{
    private static readonly WerewolfModule Module = new();

    private static GameConfiguration Configuration(params (string Key, string Value)[] options) =>
        new("werewolf", 8, 1, options.ToDictionary(o => o.Key, o => o.Value));

    [Fact]
    public void Spectators_bet_on_the_village_or_the_werewolves()
    {
        var bet = Module.Bet(Configuration(), "fr")!;

        Assert.Equal([WerewolfTeams.Village, WerewolfTeams.Werewolves], bet.Outcomes.Select(o => o.Id));
        Assert.Equal("Le village", bet.Outcomes[0].Label);
        Assert.Equal("The village", Module.Bet(Configuration(), "en")!.Outcomes[0].Label);
    }

    [Fact]
    public void The_lovers_are_an_answer_only_when_cupid_plays()
    {
        var bet = Module.Bet(Configuration((WerewolfOptions.CupidKey, "true")), "en")!;

        Assert.Contains(WerewolfTeams.Lovers, bet.Outcomes.Select(o => o.Id));
    }

    [Theory]
    [InlineData(WerewolfTeams.Village, WerewolfTeams.Village)]
    [InlineData(WerewolfTeams.Werewolves, WerewolfTeams.Werewolves)]
    [InlineData(WerewolfTeams.Lovers, WerewolfTeams.Lovers)]
    [InlineData(WerewolfTeams.Draw, null)]
    public void The_winning_answer_is_the_winning_camp_and_a_draw_refunds(string outcome, string? winner) =>
        Assert.Equal(winner, Module.BetWinner(Configuration(), outcome));
}
