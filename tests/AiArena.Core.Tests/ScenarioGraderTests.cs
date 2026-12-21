using AiArena.Core.Agents;
using AiArena.Core.Evals;
using AiArena.Core.Games;

namespace AiArena.Core.Tests;

public class ScenarioGraderTests
{
    private static GameAction Vote(int target, string? text = null) => new(0, "vote", target, text);

    [Fact]
    public void Accepted_and_rejected_targets_both_count()
    {
        var expectation = new ScenarioExpectation(["vote"], AcceptedTargets: [2, 3], RejectedTargets: [3]);
        Assert.True(ScenarioGrader.Grade(expectation, Vote(2)).Passed);
        Assert.False(ScenarioGrader.Grade(expectation, Vote(3)).Passed);
        Assert.False(ScenarioGrader.Grade(expectation, Vote(4)).Passed);
        Assert.False(ScenarioGrader.Grade(expectation, new GameAction(0, "wait")).Passed);
        Assert.False(ScenarioGrader.Grade(expectation, null).Passed);
    }

    [Fact]
    public void The_text_rule_counts_only_when_enabled_and_ignores_case_and_accents()
    {
        var words = new TextRule(false, MustContainAny: ["voyante"], MustNotContain: ["loup"]);
        var off = new ScenarioExpectation(AcceptedTargets: [2], Text: words);
        Assert.True(ScenarioGrader.Grade(off, Vote(2, "rien")).Passed);

        var on = off with { Text = words with { Enabled = true } };
        Assert.True(ScenarioGrader.Grade(on, Vote(2, "Je suis la VOYANTE.")).Passed);
        Assert.False(ScenarioGrader.Grade(on, Vote(2, "Rien à dire.")).Passed);
        Assert.False(ScenarioGrader.Grade(on, Vote(2, "Voyante : c'est un Loup.")).Passed);
        Assert.True(ScenarioGrader.Grade(new ScenarioExpectation(Text: new TextRule(true, ["Élu"])), Vote(2, "il est elu")).Passed);
    }

    [Fact]
    public void An_expectation_needs_a_criterion()
    {
        Assert.True(new ScenarioExpectation().IsEmpty);
        Assert.True(new ScenarioExpectation(Text: new TextRule(false, ["x"])).IsEmpty);
        Assert.False(new ScenarioExpectation(RejectedTargets: [1]).IsEmpty);
    }

    private sealed class ScriptedAgent(params Func<DecisionContext, AgentDecision>[] replies) : IAgent
    {
        private int _call;
        public List<string?> Errors { get; } = [];
        public AgentDescriptor Descriptor { get; } = new("S", "Test", "scripted");

        public Task<AgentDecision> DecideAsync(DecisionContext context, CancellationToken cancellationToken)
        {
            Errors.Add(context.PreviousError);
            return Task.FromResult(replies[Math.Min(_call++, replies.Length - 1)](context));
        }
    }

    private static readonly DecisionContext Context = new(0, new GameConfiguration("test", 3, 1),
        new DecisionRequest(0, "day_vote", [new ActionOption("vote", [1, 2])]), new Dictionary<string, string>(), []);

    [Fact]
    public async Task An_invalid_answer_is_asked_again_with_the_error_and_its_cost_counted()
    {
        var agent = new ScriptedAgent(
            c => new AgentDecision(new GameAction(0, "vote", 0), null, new ModelUsage(10, 1, CostUsd: 0.01m, Calls: 1)),
            c => new AgentDecision(new GameAction(0, "vote", 2), "Lui.", new ModelUsage(10, 1, CostUsd: 0.01m, Calls: 1)));
        var answer = await ScenarioTrial.AskAsync(agent, Context, 3, TimeSpan.FromSeconds(5), CancellationToken.None);

        Assert.Equal(new GameAction(0, "vote", 2), answer.Action);
        Assert.Equal(2, answer.Attempts);
        Assert.Equal(0.02m, answer.Usage.CostUsd);
        Assert.Single(answer.Errors);
        Assert.Null(agent.Errors[0]);
        Assert.NotNull(agent.Errors[1]);
    }

    [Fact]
    public async Task No_valid_answer_after_every_attempt_gives_no_action()
    {
        var agent = new ScriptedAgent(c => throw new AgentException("bad json", new ModelUsage(CostUsd: 0.01m, Calls: 1)));
        var answer = await ScenarioTrial.AskAsync(agent, Context, 2, TimeSpan.FromSeconds(5), CancellationToken.None);
        Assert.Null(answer.Action);
        Assert.Equal(2, answer.Errors.Count);
        Assert.Equal(0.02m, answer.Usage.CostUsd);
        Assert.False(ScenarioGrader.Grade(new ScenarioExpectation(AcceptedTargets: [1]), answer.Action).Passed);
    }
}
