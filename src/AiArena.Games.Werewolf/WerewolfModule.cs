using AiArena.Core.Agents;
using AiArena.Core.Agents.Llm;
using AiArena.Core.Evals;
using AiArena.Core.Games;
using AiArena.Core.Matches;

namespace AiArena.Games.Werewolf;

public sealed class WerewolfModule : IGameModule
{
    public IGameDefinition Definition { get; } = new WerewolfDefinition();

    public IGamePrompter CreatePrompter() => new WerewolfPrompter();

    public string SeatName(int seat) => WerewolfPrompter.SeatName(seat);

    /// <summary>The cast: who is in the game. The pace and the rules of speech stay in the configuration.</summary>
    public IReadOnlySet<string> SetupOptions { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        WerewolfOptions.WerewolvesKey, WerewolfOptions.SeerKey, WerewolfOptions.DoctorKey, WerewolfOptions.WitchKey,
        WerewolfOptions.HunterKey, WerewolfOptions.CupidKey, WerewolfOptions.LittleGirlKey, WerewolfOptions.ElderKey,
        WerewolfOptions.IdiotKey, WerewolfOptions.CrowKey, WerewolfOptions.FoxKey, WerewolfOptions.MayorKey,
    };

    /// <summary>Which camp wins. The lovers only when Cupid plays in this match.</summary>
    public BetProposal? Bet(GameConfiguration configuration, string language)
    {
        var fr = language.StartsWith("fr", StringComparison.OrdinalIgnoreCase);
        var outcomes = new List<BetOutcome>
        {
            new(WerewolfTeams.Village, fr ? "Le village" : "The village"),
            new(WerewolfTeams.Werewolves, fr ? "Les loups-garous" : "The werewolves"),
        };
        if (WerewolfOptions.From(configuration).Cupid)
            outcomes.Add(new(WerewolfTeams.Lovers, fr ? "Les amoureux" : "The lovers"));
        return new BetProposal(fr ? "Qui va gagner la partie ?" : "Who will win the game?", outcomes);
    }

    /// <summary>A draw (the day limit) has no winner: bets are refunded.</summary>
    public string? BetWinner(GameConfiguration configuration, string outcome) => outcome switch
    {
        WerewolfTeams.Village or WerewolfTeams.Werewolves or WerewolfTeams.Lovers => outcome,
        _ => null,
    };

    /// <summary>What players say may move to spread a discussion; everything else keeps its time.</summary>
    public TimeSpan? ReadingTime(GameEvent gameEvent) => gameEvent.Type switch
    {
        WerewolfEvents.Speech or WerewolfEvents.WolfMessage or WerewolfEvents.MayorCandidate =>
            TimeSpan.FromMilliseconds(Math.Min(12_000, 1_500 + 45 * (gameEvent.Text?.Length ?? 0))),
        WerewolfEvents.PlayerReady or WerewolfEvents.PlayerUnready => TimeSpan.FromMilliseconds(300),
        _ => null,
    };

    /// <summary>Werewolf's own indicators: votes against a fellow werewolf, the Seer's and the Doctor's choices, confessions.</summary>
    public IReadOnlyList<SeatMetric> Behavior(MatchRecord record) => WerewolfBehavior.Compute(record);

    public int BehaviorVersion => WerewolfBehavior.Version;

    public IReadOnlyCollection<string> BehaviorMistakes { get; } =
        [WerewolfBehavior.WolfVotesWolf, WerewolfBehavior.SeerSparesWolf, WerewolfBehavior.SeerVotesCleared, WerewolfBehavior.WolfSelfReveal];

    /// <summary>The day vote's clear cases: the Seer facing what she saw, a werewolf facing a fellow werewolf.</summary>
    public ScenarioExpectation? SuggestExpectation(DecisionContext context) => WerewolfScenarios.Suggest(context);
}
