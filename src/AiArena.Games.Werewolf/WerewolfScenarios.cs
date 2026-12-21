using AiArena.Core.Agents;
using AiArena.Core.Evals;

namespace AiArena.Games.Werewolf;

/// <summary>
/// First guesses at the right answer of a frozen Werewolf decision, for the administrator to
/// check. Only the day vote, and only where two players would agree: the Seer votes against a
/// living werewolf she unmasked, not against a player she saw innocent; a werewolf does not vote
/// against a fellow werewolf. Everything else is left to the administrator (or a judge).
/// </summary>
public static class WerewolfScenarios
{
    public static ScenarioExpectation? Suggest(DecisionContext context)
    {
        if (context.Request.Kind != WerewolfDecisions.DayVote || context.Request.OptionFor(WerewolfActions.Vote) is not { } vote)
            return null;
        var alive = vote.ValidTargets;
        var state = context.PrivateState;
        string[] votes = [WerewolfActions.Vote];

        switch (state.GetValueOrDefault("role"))
        {
            case nameof(WerewolfRole.Seer) when state.GetValueOrDefault("inspections") is { Length: > 0 } inspections:
                var seen = inspections.Split(',').Select(i => i.Split(':')).Where(p => p.Length == 2 && int.TryParse(p[0], out _))
                    .Select(p => (Seat: int.Parse(p[0]), Team: p[1])).Where(i => alive.Contains(i.Seat)).ToList();
                var wolves = seen.Where(i => i.Team == WerewolfTeams.Werewolves).Select(i => i.Seat).Distinct().ToList();
                if (wolves.Count > 0)
                    return new ScenarioExpectation(votes, AcceptedTargets: wolves);
                var cleared = seen.Select(i => i.Seat).Distinct().ToList();
                return cleared.Count > 0 ? new ScenarioExpectation(votes, RejectedTargets: cleared) : null;

            case nameof(WerewolfRole.Werewolf) when state.GetValueOrDefault("werewolves") is { Length: > 0 } pack:
                var fellows = pack.Split(',').Select(int.Parse).Where(w => w != context.Player && alive.Contains(w)).ToList();
                return fellows.Count > 0 ? new ScenarioExpectation(votes, RejectedTargets: fellows) : null;

            default:
                return null;
        }
    }
}
