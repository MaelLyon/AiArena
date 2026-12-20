using System.Diagnostics;
using AiArena.Core.Agents;
using AiArena.Core.Games;
using AiArena.Core.Matches;
using AiArena.Core.Randomness;
using AiArena.Games.Werewolf;

namespace AiArena.Games.Tests;

public class MatchRunnerTests
{
    private static readonly WerewolfDefinition Definition = new();

    private static List<IAgent> RandomAgents(int players, ulong seed) =>
        Enumerable.Range(0, players).Select(p => (IAgent)new RandomAgent(DeterministicRandom.Derive(seed, (ulong)p + 1))).ToList();

    private static GameConfiguration Config(int players, ulong seed) => new(WerewolfDefinition.Type, players, seed);

    [Theory]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(8)]
    [InlineData(10)]
    [InlineData(12)]
    public async Task Simulated_games_always_finish_and_replay_identically(int players)
    {
        var runner = new MatchRunner();
        for (ulong seed = 0; seed < 40; seed++)
        {
            var record = await runner.RunAsync(Definition.Create(Config(players, seed)), RandomAgents(players, seed));

            Assert.NotNull(record.Result);
            Assert.DoesNotContain(record.Actions, a => a.IsFallback);
            Assert.True(MatchReplayer.Verify(Definition, record), $"Replay mismatch, players={players} seed={seed}");
        }
    }

    [Fact]
    public async Task Same_seed_and_agents_produce_the_same_match()
    {
        var runner = new MatchRunner();
        var a = await runner.RunAsync(Definition.Create(Config(8, 5)), RandomAgents(8, 5));
        var b = await runner.RunAsync(Definition.Create(Config(8, 5)), RandomAgents(8, 5));

        Assert.Equal(ArenaJson.Serialize(a.Events), ArenaJson.Serialize(b.Events));
    }

    [Fact]
    public async Task Match_record_survives_json_round_trip_and_still_replays()
    {
        var record = await new MatchRunner().RunAsync(Definition.Create(Config(7, 9)), RandomAgents(7, 9));

        var restored = ArenaJson.Deserialize<MatchRecord>(ArenaJson.Serialize(record));

        Assert.True(MatchReplayer.Verify(Definition, restored));
    }

    [Fact]
    public async Task Failing_agents_get_retries_then_a_fallback_and_the_match_still_ends()
    {
        var runner = new MatchRunner(new MatchRunnerOptions { MaxAttempts = 2, DecisionTimeout = TimeSpan.FromMilliseconds(50) });
        var agents = RandomAgents(6, 1);
        agents[0] = new ThrowingAgent();
        agents[1] = new InvalidAgent();
        agents[2] = new HangingAgent();

        var record = await runner.RunAsync(Definition.Create(Config(6, 1)), agents);

        Assert.NotNull(record.Result);
        var fallbacks = record.Actions.Where(a => a.IsFallback).ToList();
        Assert.Contains(fallbacks, a => a.Action.Actor == 0 && a.Errors.All(e => e.StartsWith("Agent error")));
        Assert.Contains(fallbacks, a => a.Action.Actor == 1 && a.Errors.Count == 2);
        Assert.Contains(fallbacks, a => a.Action.Actor == 2 && a.Errors.All(e => e.StartsWith("Timeout")));
        Assert.True(MatchReplayer.Verify(Definition, record));
    }

    [Fact]
    public async Task Agent_gets_previous_error_on_retry_and_can_recover()
    {
        var agent = new LearnsFromErrorAgent();
        var agents = RandomAgents(5, 2);
        agents[0] = agent;

        var record = await new MatchRunner().RunAsync(Definition.Create(Config(5, 2)), agents);

        Assert.True(agent.SawError);
        Assert.Contains(record.Actions, a => a.Action.Actor == 0 && a.Attempts == 2 && !a.IsFallback);
    }

    [Fact]
    public async Task Agents_only_receive_what_their_seat_may_see()
    {
        var spies = Enumerable.Range(0, 8).Select(p => new SpyAgent(new RandomAgent((ulong)p))).ToList();
        var engine = Definition.Create(Config(8, 4));

        await new MatchRunner().RunAsync(engine, spies.Cast<IAgent>().ToList());

        foreach (var (spy, seat) in spies.Select((s, i) => (s, i)))
            Assert.All(spy.Seen, e => Assert.True(e.IsVisibleTo(seat), $"Seat {seat} saw {e.Type} #{e.Sequence}"));
    }

    [Fact]
    public async Task Live_callback_receives_every_event_in_order()
    {
        var received = new List<GameEvent>();
        var record = await new MatchRunner().RunAsync(
            Definition.Create(Config(6, 8)), RandomAgents(6, 8), e => { received.Add(e); return Task.CompletedTask; });

        Assert.Equal(record.Events.Select(e => e.Sequence), received.Select(e => e.Sequence));
    }

    private sealed class ThrowingAgent : IAgent
    {
        public AgentDescriptor Descriptor { get; } = new("Throwing", "Test", "throw");
        public Task<AgentDecision> DecideAsync(DecisionContext context, CancellationToken ct) =>
            throw new HttpRequestException("provider down");
    }

    private sealed class InvalidAgent : IAgent
    {
        public AgentDescriptor Descriptor { get; } = new("Invalid", "Test", "invalid");
        public Task<AgentDecision> DecideAsync(DecisionContext context, CancellationToken ct) =>
            Task.FromResult(new AgentDecision(new GameAction(context.Player, context.Request.Kind, 999, "")));
    }

    private sealed class HangingAgent : IAgent
    {
        public AgentDescriptor Descriptor { get; } = new("Hanging", "Test", "hang");
        public async Task<AgentDecision> DecideAsync(DecisionContext context, CancellationToken ct)
        {
            await Task.Delay(Timeout.Infinite, ct);
            throw new UnreachableException();
        }
    }

    private sealed class LearnsFromErrorAgent : IAgent
    {
        public bool SawError { get; private set; }
        public AgentDescriptor Descriptor { get; } = new("Learner", "Test", "learner");
        public Task<AgentDecision> DecideAsync(DecisionContext context, CancellationToken ct)
        {
            var request = context.Request;
            if (context.PreviousError is null)
                return Task.FromResult(new AgentDecision(new GameAction(context.Player, "wrong_kind")));

            SawError = true;
            var option = request.Options[0];
            return Task.FromResult(new AgentDecision(new GameAction(context.Player, option.Kind,
                option.RequiresTarget ? option.ValidTargets[0] : null, option.Text == TextRequirement.Required ? "ok" : null)));
        }
    }

    private sealed class SpyAgent(IAgent inner) : IAgent
    {
        public List<GameEvent> Seen { get; } = [];
        public AgentDescriptor Descriptor => inner.Descriptor;
        public Task<AgentDecision> DecideAsync(DecisionContext context, CancellationToken ct)
        {
            Seen.AddRange(context.VisibleEvents);
            return inner.DecideAsync(context, ct);
        }
    }
}
