using AiArena.Core.Agents;
using AiArena.Core.Evals;
using AiArena.Core.Games;
using AiArena.Games;
using AiArena.Orchestration.Evals;
using AiArena.Orchestration.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AiArena.Orchestration.Tests;

public class EvalServiceTests
{
    private static EvalService Service(TestArena arena, IAgentFactory agents, TimeProvider? time = null) => new(
        arena.Contexts, arena.Store, GameCatalog.Modules, agents,
        new BudgetGuard(arena.Store, arena.Settings, time ?? TimeProvider.System, NullLogger<BudgetGuard>.Instance),
        arena.Settings, time ?? TimeProvider.System, NullLogger<EvalService>.Instance);

    /// <summary>Answers the vote of every scenario with the target the model's name points at: "good" an accepted one, "bad" a rejected one.</summary>
    private sealed class Voter(string model, decimal cost) : IAgent
    {
        public AgentDescriptor Descriptor { get; } = new("Voter", "Test", model);

        public Task<AgentDecision> DecideAsync(DecisionContext context, CancellationToken ct)
        {
            var targets = context.Request.Options.Single(o => o.Kind == "vote").ValidTargets;
            var target = model.StartsWith("good") ? targets[0] : targets[1];
            return Task.FromResult(new AgentDecision(new GameAction(context.Player, "vote", target), "Raisonnement.",
                new ModelUsage(100, 10, 0, 0, cost, 1)));
        }
    }

    private static DelegateAgentFactory Voters(decimal cost = 0m) => new((plan, _, _) => new Voter(plan.Model, cost));

    /// <summary>Plays a match and freezes its first vote, expecting the first valid target and refusing the second.</summary>
    private static async Task<ScenarioView> VoteScenarioAsync(TestArena arena, EvalService evals, bool validate = true)
    {
        if (!(await arena.Store.ListAsync(MatchStatus.Completed, 1, true)).Any())
            Assert.Equal(CycleOutcome.Completed, await arena.Orchestrator().RunCycleAsync());
        var match = (await arena.Store.ListAsync(MatchStatus.Completed, 1, true)).Single();
        var record = (await arena.Store.LoadRecordAsync(match.Id))!;
        var vote = record.Actions.First(a => a.Action.Kind == "vote").Index;

        var (scenario, error) = await evals.CreateFromMatchAsync(match.Id, vote, "test");
        Assert.Null(error);
        var targets = scenario!.Options.Single(o => o.Kind == "vote").Targets;
        Assert.Null(await evals.UpdateAsync(scenario.Id, new ScenarioUpdate(
            Expectation: new ScenarioExpectation(["vote"], [targets[0]], [targets[1]]),
            Status: validate ? ScenarioStatus.Validated : null)));
        return (await evals.GetAsync(scenario.Id))!;
    }

    [Fact]
    public async Task A_decision_of_a_finished_match_becomes_a_draft_scenario_once()
    {
        using var arena = new TestArena();
        Assert.Equal(CycleOutcome.Completed, await arena.Orchestrator().RunCycleAsync());
        var evals = Service(arena, Voters());
        var match = (await arena.Store.ListAsync(MatchStatus.Completed, 1, true)).Single();
        var record = (await arena.Store.LoadRecordAsync(match.Id))!;
        var vote = record.Actions.First(a => a.Action.Kind == "vote");

        var (scenario, error) = await evals.CreateFromMatchAsync(match.Id, vote.Index, "wolf_votes_wolf");
        Assert.Null(error);
        Assert.Equal(ScenarioStatus.Draft, scenario!.Status);
        Assert.Equal(vote.Action.Actor, scenario.Player);
        Assert.Equal("vote", scenario.Played!.Kind);
        Assert.Equal(match.Number, scenario.SourceMatchNumber);
        Assert.Equal("wolf_votes_wolf", scenario.SourceIndicator);
        Assert.Equal(1, scenario.Number);

        // The same decision again: the same scenario.
        var (again, _) = await evals.CreateFromMatchAsync(match.Id, vote.Index, null);
        Assert.Equal(scenario.Id, again!.Id);
        Assert.Single(await evals.ListAsync(null));

        // What the models will read, written by the current prompter.
        var prompt = await evals.PromptAsync(scenario.Id);
        Assert.False(string.IsNullOrWhiteSpace(prompt!.System));
        Assert.False(string.IsNullOrWhiteSpace(prompt.Instruction));

        Assert.NotNull((await evals.CreateFromMatchAsync(match.Id, record.Actions.Count + 5, null)).Error);
        Assert.NotNull((await evals.CreateFromMatchAsync(Guid.NewGuid(), 0, null)).Error);
    }

    [Fact]
    public async Task Only_a_scenario_with_a_sound_expectation_can_be_validated()
    {
        using var arena = new TestArena();
        var evals = Service(arena, Voters());
        var scenario = await VoteScenarioAsync(arena, evals, validate: false);
        Assert.Equal("admin", scenario.ExpectedBy);

        Assert.NotNull(await evals.UpdateAsync(scenario.Id, new ScenarioUpdate(Expectation: new ScenarioExpectation(AcceptedTargets: [99]))));
        Assert.NotNull(await evals.UpdateAsync(scenario.Id, new ScenarioUpdate(Expectation: new ScenarioExpectation(Actions: ["fly"]))));
        Assert.NotNull(await evals.UpdateAsync(scenario.Id, new ScenarioUpdate(Expectation: new ScenarioExpectation(AcceptedTargets: [1], RejectedTargets: [1]))));
        Assert.NotNull(await evals.UpdateAsync(scenario.Id, new ScenarioUpdate(Expectation: new ScenarioExpectation(), Status: ScenarioStatus.Validated)));

        Assert.Null(await evals.UpdateAsync(scenario.Id, new ScenarioUpdate(Status: ScenarioStatus.Validated, Title: "Vote du jour", Notes: "à revoir")));
        var saved = (await evals.GetAsync(scenario.Id))!;
        Assert.Equal(ScenarioStatus.Validated, saved.Status);
        Assert.Equal("Vote du jour", saved.Title);
        Assert.Single(await evals.ListAsync(ScenarioStatus.Validated));
        Assert.Empty(await evals.ListAsync(ScenarioStatus.Draft));

        Assert.True(await evals.DeleteAsync(scenario.Id));
        Assert.Empty(await evals.ListAsync(null));
    }

    [Fact]
    public async Task A_run_asks_every_validated_scenario_to_every_model_k_times_and_grades_them()
    {
        using var arena = new TestArena();
        var evals = Service(arena, Voters(cost: 0.01m));
        var scenario = await VoteScenarioAsync(arena, evals);
        await VoteScenarioAsync(arena, evals, validate: false); // same decision: no second scenario

        Assert.NotNull((await evals.StartAsync(new EvalStartRequest(Models: []), "manual")).Error); // the roster has only "random"
        var (run, error) = await evals.StartAsync(new EvalStartRequest(["good-model", "bad-model"], Trials: 3, MaxCostUsd: 1m), "manual");
        Assert.Null(error);
        Assert.Equal(6, run!.TrialsPlanned);
        await evals.WaitAsync();

        var detail = (await evals.RunAsync(run.Id))!;
        Assert.Equal(EvalRunStatus.Completed, detail.Run.Status);
        Assert.Equal(6, detail.Run.TrialsDone);
        Assert.Equal(0.06m, detail.Run.CostUsd);
        var good = detail.Run.Results.Single(r => r.Model == "good-model");
        Assert.Equal((3, 3, 1, 1), (good.Passed, good.Total, good.AllPassed, good.AnyPassed));
        var bad = detail.Run.Results.Single(r => r.Model == "bad-model");
        Assert.Equal((0, 3, 0, 0), (bad.Passed, bad.Total, bad.AllPassed, bad.AnyPassed));
        Assert.Equal(2, detail.Cells.Count);

        var trials = await evals.TrialsAsync(run.Id, scenario.Id, "bad-model");
        Assert.Equal([1, 2, 3], trials.Select(t => t.Trial));
        Assert.All(trials, t => Assert.False(t.Passed));
        Assert.All(trials, t => Assert.Equal("Raisonnement.", t.Thought));

        // Runs spend the arena's budget.
        Assert.Equal(0.06m, await arena.Store.SpentSinceAsync(DateTime.UtcNow.AddDays(-1)));
        Assert.Equal(2, (await evals.GetAsync(scenario.Id))!.Last.Count);
    }

    [Fact]
    public async Task A_run_stops_at_its_ceiling()
    {
        using var arena = new TestArena();
        var evals = Service(arena, Voters(cost: 0.3m));
        await VoteScenarioAsync(arena, evals);

        var (run, _) = await evals.StartAsync(new EvalStartRequest(["good-model", "bad-model"], Trials: 5, MaxCostUsd: 1m), "manual");
        await evals.WaitAsync();
        var saved = (await evals.RunAsync(run!.Id))!.Run;
        Assert.Equal(EvalRunStatus.Stopped, saved.Status);
        // Both models answer each trial: two trials reach 1.20 $, then it stops.
        Assert.Equal(4, saved.TrialsDone);
        Assert.Contains("Plafond", saved.Error);
    }

    [Fact]
    public async Task A_run_needs_budget_and_validated_scenarios()
    {
        using var arena = new TestArena();
        var evals = Service(arena, Voters());
        Assert.Contains("scénario", (await evals.StartAsync(new EvalStartRequest(["good-model"]), "manual")).Error);
        await VoteScenarioAsync(arena, evals);
        Assert.Contains("Budget", (await evals.StartAsync(new EvalStartRequest(["good-model"], MaxCostUsd: 50m), "manual")).Error);
        Assert.NotNull((await evals.StartAsync(new EvalStartRequest(["good-model"], Trials: 0), "manual")).Error);
    }

    [Fact]
    public async Task One_run_at_a_time_and_it_can_be_stopped()
    {
        using var arena = new TestArena();
        var gate = new TaskCompletionSource();
        var evals = Service(arena, new DelegateAgentFactory((plan, _, _) => new SlowVoter(gate.Task)));
        await VoteScenarioAsync(arena, evals);

        var (run, _) = await evals.StartAsync(new EvalStartRequest(["good-model"], Trials: 3), "manual");
        Assert.Equal(run!.Id, evals.RunningId);
        Assert.Contains("déjà", (await evals.StartAsync(new EvalStartRequest(["good-model"]), "manual")).Error);

        Assert.True(evals.Stop(run.Id));
        gate.SetResult();
        await evals.WaitAsync();
        Assert.Null(evals.RunningId);
        Assert.Equal(EvalRunStatus.Stopped, (await evals.RunAsync(run.Id))!.Run.Status);
    }

    private sealed class SlowVoter(Task gate) : IAgent
    {
        public AgentDescriptor Descriptor { get; } = new("Slow", "Test", "good-model");

        public async Task<AgentDecision> DecideAsync(DecisionContext context, CancellationToken ct)
        {
            await gate.WaitAsync(ct);
            var target = context.Request.Options.Single(o => o.Kind == "vote").ValidTargets[0];
            return new AgentDecision(new GameAction(context.Player, "vote", target));
        }
    }

    [Fact]
    public async Task Settings_are_kept_and_checked()
    {
        using var arena = new TestArena();
        var evals = Service(arena, Voters());
        Assert.Equal(EvalSettings.Default, await evals.GetSettingsAsync());
        var mine = new EvalSettings(true, DayOfWeek.Sunday, 22, ["good-model"], 5, 2m);
        Assert.Null(await evals.SaveSettingsAsync(mine));
        var saved = await evals.GetSettingsAsync();
        Assert.Equal((true, DayOfWeek.Sunday, 22, 5, 2m), (saved.Weekly, saved.Day, saved.HourUtc, saved.Trials, saved.MaxCostUsd));
        Assert.Equal(["good-model"], saved.Models);
        Assert.NotNull(await evals.SaveSettingsAsync(mine with { Trials = 0 }));
        Assert.NotNull(await evals.SaveSettingsAsync(mine with { HourUtc = 24 }));
    }

    [Theory]
    [InlineData("2026-12-21T10:00:00", DayOfWeek.Monday, 3, "2026-12-21T03:00:00")] // Monday, after the slot
    [InlineData("2026-12-21T02:00:00", DayOfWeek.Monday, 3, "2026-12-14T03:00:00")] // Monday, before it
    [InlineData("2026-12-23T12:00:00", DayOfWeek.Sunday, 22, "2026-12-20T22:00:00")]
    public void The_last_weekly_slot(string now, DayOfWeek day, int hour, string slot) =>
        Assert.Equal(DateTime.Parse(slot), EvalScheduler.LastSlot(DateTime.Parse(now), day, hour));

    [Fact]
    public async Task The_weekly_run_starts_once_in_its_window()
    {
        using var arena = new TestArena();
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 21, 2, 0, 0, TimeSpan.Zero)); // Monday 02:00
        var evals = Service(arena, Voters(), time);
        var scheduler = new EvalScheduler(evals, arena.Contexts, time, NullLogger<EvalScheduler>.Instance);
        await VoteScenarioAsync(arena, evals);

        Assert.False(await scheduler.TickAsync(CancellationToken.None)); // not asked for
        Assert.Null(await evals.SaveSettingsAsync(EvalSettings.Default with { Weekly = true, Models = ["good-model"], Trials = 1 }));
        Assert.False(await scheduler.TickAsync(CancellationToken.None)); // last slot a week ago

        time.SetUtcNow(new DateTimeOffset(2026, 12, 21, 3, 5, 0, TimeSpan.Zero));
        Assert.True(await scheduler.TickAsync(CancellationToken.None));
        await evals.WaitAsync();
        time.Advance(TimeSpan.FromHours(2));
        Assert.False(await scheduler.TickAsync(CancellationToken.None)); // already run

        await using var db = await arena.Contexts.CreateDbContextAsync();
        Assert.Equal("weekly", (await db.EvalRuns.SingleAsync()).Trigger);
    }
}
