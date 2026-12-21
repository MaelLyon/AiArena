using AiArena.Core.Agents;
using AiArena.Core.Evals;
using AiArena.Core.Games;
using AiArena.Core.Matches;
using AiArena.Core.Randomness;
using AiArena.Games.Werewolf;
using static AiArena.Games.Tests.WerewolfTestKit;

namespace AiArena.Games.Tests;

public class ScenarioTests
{
    /// <summary>Plays at random and keeps every context it was given, by the order it answered.</summary>
    private sealed class RecordingAgent(ulong seed, List<(int Player, DecisionContext Context)> seen) : IAgent
    {
        private readonly RandomAgent _inner = new(seed);
        public AgentDescriptor Descriptor => _inner.Descriptor;

        public Task<AgentDecision> DecideAsync(DecisionContext context, CancellationToken cancellationToken)
        {
            lock (seen)
                seen.Add((context.Player, context));
            return _inner.DecideAsync(context, cancellationToken);
        }
    }

    [Fact]
    public async Task A_captured_situation_is_exactly_what_the_player_was_given()
    {
        var definition = new WerewolfDefinition();
        for (ulong seed = 0; seed < 5; seed++)
        {
            var configuration = new GameConfiguration(WerewolfDefinition.Type, 8, seed,
                new Dictionary<string, string> { [WerewolfOptions.WerewolvesKey] = "2", [WerewolfOptions.MayorKey] = "true", [WerewolfOptions.WitchKey] = "true" });
            var seen = new List<(int Player, DecisionContext Context)>();
            var agents = Enumerable.Range(0, 8).Select(p => (IAgent)new RecordingAgent(DeterministicRandom.Derive(seed, (ulong)p + 1), seen)).ToList();
            var record = await new MatchRunner().RunAsync(definition.Create(configuration), agents);

            // Simultaneous decisions are asked in parallel: match each action with its player's next context.
            var next = seen.GroupBy(s => s.Player).ToDictionary(g => g.Key, g => new Queue<DecisionContext>(g.Select(s => s.Context)));
            foreach (var action in record.Actions)
            {
                var given = next[action.Action.Actor].Dequeue();
                var captured = ScenarioCapture.Capture(definition, configuration, record.Actions, action.Index);
                Assert.Equal(ArenaJson.Serialize(given), ArenaJson.Serialize(captured));
            }
        }
    }

    [Fact]
    public void The_seer_facing_a_werewolf_she_unmasked_is_expected_to_vote_against_it()
    {
        var engine = Create(8, 1, (WerewolfOptions.WerewolvesKey, "2"));
        var seer = Seats(engine, WerewolfRole.Seer)[0];
        var wolf = Seats(engine, WerewolfRole.Werewolf)[0];
        var villager = Seats(engine, WerewolfRole.Villager)[0];
        var actions = DriveRecorded(engine, r => r.Kind switch
        {
            WerewolfDecisions.SeerInspect => new GameAction(seer, WerewolfActions.Inspect, wolf),
            WerewolfDecisions.WolfKill => new GameAction(r.Player, WerewolfActions.Kill, villager),
            WerewolfDecisions.DoctorProtect => new GameAction(r.Player, WerewolfActions.Protect, r.Player),
            _ => null,
        }, until: () => engine.PendingDecisions.Any(r => r.Kind == WerewolfDecisions.DayVote));
        var request = engine.PendingDecisions.First(r => r.Player == seer);
        var context = new DecisionContext(seer, engine.Configuration, request, engine.GetPrivateState(seer), engine.EventsVisibleTo(seer).ToList());

        var expected = WerewolfScenarios.Suggest(context);
        Assert.NotNull(expected);
        Assert.Equal([wolf], expected.AcceptedTargets);
        Assert.True(ScenarioGrader.Grade(expected, new GameAction(seer, WerewolfActions.Vote, wolf)).Passed);
        Assert.False(ScenarioGrader.Grade(expected, new GameAction(seer, WerewolfActions.Vote, villager == seer ? wolf : Seats(engine, WerewolfRole.Doctor)[0])).Passed);

        // A werewolf at the same vote: not against the fellow werewolf.
        var other = Seats(engine, WerewolfRole.Werewolf)[1];
        var wolfContext = new DecisionContext(wolf, engine.Configuration, engine.PendingDecisions.First(r => r.Player == wolf),
            engine.GetPrivateState(wolf), engine.EventsVisibleTo(wolf).ToList());
        Assert.Equal([other], WerewolfScenarios.Suggest(wolfContext)!.RejectedTargets);
        // A plain villager: no clear answer, left to the administrator.
        var plain = Seats(engine, WerewolfRole.Villager).First(engine.IsAlive);
        Assert.Null(WerewolfScenarios.Suggest(new DecisionContext(plain, engine.Configuration, engine.PendingDecisions.First(r => r.Player == plain),
            engine.GetPrivateState(plain), engine.EventsVisibleTo(plain).ToList())));
        Assert.NotEmpty(actions);
    }

    [Fact]
    public void A_seer_who_only_saw_innocents_must_not_vote_against_them()
    {
        var engine = Create(8, 1, (WerewolfOptions.WerewolvesKey, "2"));
        var seer = Seats(engine, WerewolfRole.Seer)[0];
        var doctor = Seats(engine, WerewolfRole.Doctor)[0];
        var villager = Seats(engine, WerewolfRole.Villager)[0];
        DriveRecorded(engine, r => r.Kind switch
        {
            WerewolfDecisions.SeerInspect => new GameAction(seer, WerewolfActions.Inspect, doctor),
            WerewolfDecisions.WolfKill => new GameAction(r.Player, WerewolfActions.Kill, villager),
            WerewolfDecisions.DoctorProtect => new GameAction(r.Player, WerewolfActions.Protect, r.Player),
            _ => null,
        }, until: () => engine.PendingDecisions.Any(r => r.Kind == WerewolfDecisions.DayVote));
        var context = new DecisionContext(seer, engine.Configuration, engine.PendingDecisions.First(r => r.Player == seer),
            engine.GetPrivateState(seer), engine.EventsVisibleTo(seer).ToList());

        var expected = WerewolfScenarios.Suggest(context)!;
        Assert.Null(expected.AcceptedTargets);
        Assert.Equal([doctor], expected.RejectedTargets);
        Assert.False(ScenarioGrader.Grade(expected, new GameAction(seer, WerewolfActions.Vote, doctor)).Passed);
        Assert.True(ScenarioGrader.Grade(expected, new GameAction(seer, WerewolfActions.Vote, Seats(engine, WerewolfRole.Werewolf)[0])).Passed);
    }
}
