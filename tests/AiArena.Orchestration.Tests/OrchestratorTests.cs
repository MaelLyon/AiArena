using AiArena.Core.Agents;
using AiArena.Core.Matches;
using AiArena.Games;
using AiArena.Orchestration;
using AiArena.Orchestration.Persistence;
using AiArena.Providers;

namespace AiArena.Orchestration.Tests;

public class OrchestratorTests
{
    [Fact]
    public async Task Matches_follow_each_other_and_are_saved_completely()
    {
        using var arena = new TestArena();
        var orchestrator = arena.Orchestrator();

        for (var i = 0; i < 3; i++)
            Assert.Equal(CycleOutcome.Completed, await orchestrator.RunCycleAsync());

        Assert.Equal(3, await arena.Store.CountAsync(MatchStatus.Completed));
        Assert.Equal(arena.Settings.QueueSize - 1, await arena.Store.CountAsync(MatchStatus.Scheduled));

        foreach (var match in await arena.Store.ListAsync(MatchStatus.Completed, 10, newestFirst: false))
        {
            Assert.True(match.ReplayVerified);
            Assert.All(match.Seats, s => Assert.NotNull(s.Role));
            Assert.Contains(match.Seats, s => s.Won == true);

            var record = await arena.Store.LoadRecordAsync(match.Id);
            Assert.NotNull(record);
            Assert.Equal(match.ActionCount, record.Actions.Count);
            Assert.Equal(match.EventCount, record.Events.Count);
            Assert.Equal(Enumerable.Range(0, record.Events.Count), record.Events.Select(e => e.Sequence));
            Assert.True(MatchReplayer.Verify(arena.Registry.Get(match.GameType), record));
        }
    }

    [Fact]
    public async Task An_interrupted_match_resumes_where_it_stopped_and_ends_as_if_never_interrupted()
    {
        using var arena = new TestArena();
        using var crash = new CancellationTokenSource();
        var decisions = 0;
        var crashing = arena.Orchestrator(new DelegateAgentFactory((_, _, _) =>
            new FirstChoiceAgent(beforeDecision: () => { if (++decisions == 12) crash.Cancel(); })));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => crashing.RunCycleAsync(crash.Token));

        var interrupted = Assert.Single(await arena.Store.ListAsync(MatchStatus.Running, 10, false));
        Assert.InRange(interrupted.ActionCount, 1, 11);
        Assert.Equal(interrupted.ActionCount, (await arena.Store.LoadActionsAsync(interrupted.Id)).Count);

        var steady = new DelegateAgentFactory((_, _, _) => new FirstChoiceAgent());
        Assert.Equal(CycleOutcome.Completed, await arena.Orchestrator(steady).RunCycleAsync());

        var resumed = (await arena.Store.GetAsync(interrupted.Id))!;
        Assert.Equal(MatchStatus.Completed, resumed.Status);
        Assert.Equal(1, resumed.Resumes);
        var record = (await arena.Store.LoadRecordAsync(resumed.Id))!;

        // The same match played in one go gives exactly the same events.
        var plan = MatchStore.PlanOf(resumed);
        var reference = await new MatchRunner().RunAsync(
            arena.Registry.Get(plan.Configuration.GameType).Create(plan.Configuration),
            plan.Seats.Select(_ => (IAgent)new FirstChoiceAgent()).ToList());
        Assert.Equal(ArenaJson.Serialize(reference.Events), ArenaJson.Serialize(record.Events));
        Assert.Equal(reference.Actions.Select(a => a.Action), record.Actions.Select(a => a.Action));
    }

    [Fact]
    public async Task A_match_interrupted_too_often_is_given_up()
    {
        var settings = TestArena.Defaults();
        settings.MaxResumes = 1;
        using var arena = new TestArena(settings);
        // Two crashes: the first run, then its only allowed resume.

        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var crash = new CancellationTokenSource();
            var count = 0;
            var crashing = arena.Orchestrator(new DelegateAgentFactory((_, _, _) =>
                new FirstChoiceAgent(beforeDecision: () => { if (++count == 8) crash.Cancel(); })));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => crashing.RunCycleAsync(crash.Token));
        }

        Assert.Equal(CycleOutcome.Failed, await arena.Orchestrator().RunCycleAsync());
        var match = Assert.Single(await arena.Store.ListAsync(MatchStatus.Failed, 10, false));
        Assert.Contains("given up", match.Error);
    }

    [Fact]
    public async Task A_match_that_costs_too_much_is_aborted_and_the_budget_then_blocks_new_matches()
    {
        var settings = TestArena.Defaults();
        settings.Roster = [new RosterEntry { Model = "anthropic:claude-haiku-5-5" }];
        settings.Budget = new BudgetSettings { MonthlyUsd = 0.9m, MaxPerMatchUsd = 0.5m };
        using var arena = new TestArena(settings);
        var expensive = new DelegateAgentFactory((seat, _, _) => new FirstChoiceAgent(seat.Model, cost: 0.1m));
        var orchestrator = arena.Orchestrator(expensive);

        Assert.Equal(CycleOutcome.Aborted, await orchestrator.RunCycleAsync());
        var aborted = Assert.Single(await arena.Store.ListAsync(MatchStatus.Aborted, 10, false));
        Assert.InRange(aborted.CostUsd, 0.5m, 0.5m + 8 * 0.1m);
        Assert.Equal(aborted.CostUsd, aborted.Seats.Sum(s => s.CostUsd));

        var status = await new BudgetGuard(arena.Store, settings, TimeProvider.System,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<BudgetGuard>.Instance).GetStatusAsync();
        Assert.Equal(aborted.CostUsd, status.MonthSpent);

        Assert.Equal(CycleOutcome.WaitingForBudget, await orchestrator.RunCycleAsync());
        Assert.Equal(0, await arena.Store.CountAsync(MatchStatus.Running));
    }

    [Fact]
    public async Task Simulated_matches_need_no_budget()
    {
        var settings = TestArena.Defaults();
        settings.Budget = new BudgetSettings { MonthlyUsd = 0m, MaxPerMatchUsd = 0.5m };
        using var arena = new TestArena(settings);

        Assert.Equal(CycleOutcome.Completed, await arena.Orchestrator().RunCycleAsync());
    }

    [Fact]
    public async Task Daily_limit_counts_too()
    {
        var settings = TestArena.Defaults();
        settings.Roster = [new RosterEntry { Model = "anthropic:claude-haiku-5-5" }];
        settings.Budget = new BudgetSettings { MonthlyUsd = 100m, DailyUsd = 0.3m, MaxPerMatchUsd = 0.5m };
        using var arena = new TestArena(settings);

        Assert.Equal(CycleOutcome.WaitingForBudget, await arena.Orchestrator().RunCycleAsync());
        Assert.Equal(settings.QueueSize, await arena.Store.CountAsync(MatchStatus.Scheduled));
    }

    [Fact]
    public async Task On_demand_mode_plays_one_match_per_request_and_nothing_otherwise()
    {
        var settings = TestArena.Defaults();
        settings.StartMode = "on-demand";
        // The loop ends after one match, so the test never reads the database while it runs:
        // the in-memory database has a single connection.
        settings.StopAfterMatches = 1;
        using var arena = new TestArena(settings);
        var orchestrator = arena.Orchestrator();

        await orchestrator.StartAsync(CancellationToken.None);
        try
        {
            await Task.Delay(500);
            Assert.Equal(0, await arena.Store.CountAsync(MatchStatus.Completed));
            Assert.Equal(0, await arena.Store.CountAsync(MatchStatus.Scheduled));

            var request = await orchestrator.RequestMatchAsync();
            Assert.True(request.Accepted);
            Assert.NotNull(request.Number);
            await orchestrator.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(30));

            Assert.Equal(1, await arena.Store.CountAsync(MatchStatus.Completed));
            Assert.Equal(0, await arena.Store.CountAsync(MatchStatus.Scheduled));
        }
        finally
        {
            await orchestrator.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task A_set_up_match_is_queued_as_chosen_and_an_impossible_one_is_refused()
    {
        var settings = TestArena.Defaults();
        settings.StartMode = "on-demand";
        using var arena = new TestArena(settings);
        var orchestrator = arena.Orchestrator();

        var refused = await orchestrator.RequestMatchAsync(new MatchSetup(6, Options: new Dictionary<string, string> { ["werewolves"] = "5" }));
        Assert.False(refused.Accepted);
        Assert.False(string.IsNullOrWhiteSpace(refused.Message));
        Assert.False((await orchestrator.RequestMatchAsync(new MatchSetup(Seats: ["random"]))).Accepted);
        Assert.False((await orchestrator.RequestMatchAsync(new MatchSetup(Language: "klingon"))).Accepted);

        var accepted = await orchestrator.RequestMatchAsync(new MatchSetup(7, ["random", null, null, null, null, null, null],
            new Dictionary<string, string> { ["witch"] = "false", ["werewolves"] = "2" }));
        Assert.True(accepted.Accepted);
        var match = Assert.Single(await arena.Store.ListAsync(MatchStatus.Scheduled, 10, newestFirst: false));
        Assert.Equal(7, match.Seats.Count);
        var configuration = ArenaJson.Deserialize<AiArena.Core.Games.GameConfiguration>(match.ConfigurationJson);
        Assert.Equal(("false", "2"), (configuration.GetOption("witch"), configuration.GetOption("werewolves")));
    }

    [Fact]
    public async Task Requested_matches_are_queued_limited_and_can_be_removed()
    {
        var settings = TestArena.Defaults();
        settings.StartMode = "on-demand";
        settings.MaxPendingRequests = 2;
        using var arena = new TestArena(settings);
        var orchestrator = arena.Orchestrator();

        Assert.Equal(CycleOutcome.NothingRequested, await orchestrator.RunCycleAsync());
        Assert.True((await orchestrator.RequestMatchAsync()).Accepted);
        Assert.True((await orchestrator.RequestMatchAsync()).Accepted);
        var refused = await orchestrator.RequestMatchAsync();
        Assert.False(refused.Accepted);
        Assert.Equal(2, refused.Pending);

        var queued = await arena.Store.ListAsync(MatchStatus.Scheduled, 10, newestFirst: false);
        Assert.True(await arena.Store.CancelScheduledAsync(queued[0].Id));
        Assert.False(await arena.Store.CancelScheduledAsync(queued[0].Id));

        Assert.Equal(CycleOutcome.Completed, await orchestrator.RunCycleAsync());
        Assert.False(await arena.Store.CancelScheduledAsync(queued[1].Id));
        Assert.Equal(CycleOutcome.NothingRequested, await orchestrator.RunCycleAsync());
        Assert.Equal(1, await arena.Store.CountAsync(MatchStatus.Completed));

        using var continuous = new TestArena();
        Assert.False((await continuous.Orchestrator().RequestMatchAsync()).Accepted);
    }

    [Fact]
    public async Task A_match_with_its_own_ceiling_stops_there_and_a_bad_ceiling_is_refused()
    {
        var settings = TestArena.Defaults();
        settings.StartMode = "on-demand";
        settings.Roster = [new RosterEntry { Model = "anthropic:claude-haiku-5-5" }];
        settings.Budget = new BudgetSettings { MonthlyUsd = 10m, MaxPerMatchUsd = 5m };
        using var arena = new TestArena(settings);
        var orchestrator = arena.Orchestrator(new DelegateAgentFactory((seat, _, _) => new FirstChoiceAgent(seat.Model, cost: 0.1m)));

        Assert.False((await orchestrator.RequestMatchAsync(new MatchSetup(MaxCostUsd: 0m))).Accepted);
        Assert.False((await orchestrator.RequestMatchAsync(new MatchSetup(MaxCostUsd: 500m))).Accepted);
        Assert.True((await orchestrator.RequestMatchAsync(new MatchSetup(MaxCostUsd: 0.3m))).Accepted);

        Assert.Equal(CycleOutcome.Aborted, await orchestrator.RunCycleAsync());
        var aborted = Assert.Single(await arena.Store.ListAsync(MatchStatus.Aborted, 10, false));
        Assert.Equal(0.3m, aborted.MaxCostUsd);
        Assert.InRange(aborted.CostUsd, 0.3m, 1m);

        // Resumed where it stopped, with a higher ceiling.
        Assert.NotNull(await orchestrator.ResumeStoppedAsync(aborted.Id, 0.2m));
        Assert.Null(await orchestrator.ResumeStoppedAsync(aborted.Id, 0.6m));
        Assert.Equal(CycleOutcome.Aborted, await orchestrator.RunCycleAsync());
        var resumed = (await arena.Store.GetAsync(aborted.Id))!;
        Assert.Equal((MatchStatus.Aborted, 0.6m, 1), (resumed.Status, resumed.MaxCostUsd, resumed.Resumes));
        Assert.InRange(resumed.CostUsd, 0.6m, 1m);
        Assert.True(resumed.ActionCount > aborted.ActionCount);
    }

    [Fact]
    public async Task A_match_stopped_by_an_administrator_ends_aborted_and_is_never_broadcast()
    {
        using var arena = new TestArena();
        ArenaOrchestrator? orchestrator = null;
        var decisions = 0;
        orchestrator = arena.Orchestrator(new DelegateAgentFactory((_, _, _) => new FirstChoiceAgent(beforeDecision: () =>
        {
            if (++decisions == 5)
                Assert.True(orchestrator!.StopCurrentMatch(orchestrator.CurrentMatchId!.Value));
        })));

        Assert.Equal(CycleOutcome.Aborted, await orchestrator.RunCycleAsync());

        var match = Assert.Single(await arena.Store.ListAsync(MatchStatus.Aborted, 10, newestFirst: false));
        Assert.Equal("Stopped by an administrator.", match.Error);
        Assert.Null(orchestrator.CurrentMatchId);
        Assert.False(orchestrator.StopCurrentMatch(match.Id));
        Assert.Null(await arena.Store.NextToBroadcastAsync(replayWhenIdle: true));
    }

    [Fact]
    public async Task A_played_match_can_be_dropped_from_the_channel_queue()
    {
        using var arena = new TestArena();
        Assert.Equal(CycleOutcome.Completed, await arena.Orchestrator().RunCycleAsync());
        var match = (await arena.Store.ListUnbroadcastAsync(10))[0];

        Assert.True(await arena.Store.DropFromBroadcastAsync(match.Id, DateTime.UtcNow));
        Assert.False(await arena.Store.DropFromBroadcastAsync(match.Id, DateTime.UtcNow));
        Assert.Empty(await arena.Store.ListUnbroadcastAsync(10));
    }

    [Fact]
    public async Task On_demand_match_without_budget_is_removed_not_kept_for_later()
    {
        var settings = TestArena.Defaults();
        settings.StartMode = "on-demand";
        settings.Roster = [new RosterEntry { Model = "anthropic:claude-haiku-5-5" }];
        settings.Budget = new BudgetSettings { MonthlyUsd = 100m, DailyUsd = 0.3m, MaxPerMatchUsd = 0.5m };
        using var arena = new TestArena(settings);
        var orchestrator = arena.Orchestrator();

        Assert.True((await orchestrator.RequestMatchAsync()).Accepted);
        Assert.Equal(CycleOutcome.WaitingForBudget, await orchestrator.RunCycleAsync());
        Assert.Equal(0, await arena.Store.CountAsync(MatchStatus.Scheduled));
    }

    [Fact]
    public void Unknown_start_mode_is_refused()
    {
        var settings = TestArena.Defaults();
        settings.StartMode = "sometimes";
        Assert.Throws<InvalidOperationException>(settings.Validate);
    }

    [Fact]
    public void Unpriced_models_are_refused_unless_allowed()
    {
        var settings = TestArena.Defaults();
        settings.Roster = [new RosterEntry { Model = "random" }, new RosterEntry { Model = "openai:some-model" }];
        var pricing = PricingCatalog.CreateDefault();

        var error = Assert.Throws<InvalidOperationException>(() => RosterValidator.Validate(settings, pricing, null));
        Assert.Contains("openai:some-model", error.Message);

        settings.Budget.AllowUnpricedModels = true;
        RosterValidator.Validate(settings, pricing, null);

        settings.Roster = [new RosterEntry { Model = "anthropic:claude-sonnet-5-5@low" }];
        settings.Budget.AllowUnpricedModels = false;
        RosterValidator.Validate(settings, pricing, null);
    }
}

public class LineupGeneratorTests
{
    private static ArenaSettings Settings() => new()
    {
        Roster =
        [
            new RosterEntry { Model = "anthropic:claude-haiku-5-5", Weight = 3 },
            new RosterEntry { Model = "random", Weight = 1 },
            new RosterEntry { Model = "anthropic:claude-opus-5-5", Enabled = false },
            new RosterEntry { Model = "anthropic:claude-sonnet-5-5", Weight = 0 },
        ],
        MinPlayers = 5,
        MaxPlayers = 9,
        Languages = ["fr", "en"],
        MemoryModes = ["full", "none"],
        RankedShare = 0.5,
        GameOptions = new() { ["discussionSeconds"] = "120" },
    };

    [Fact]
    public void A_setup_fixes_the_players_the_chosen_seats_and_the_options()
    {
        var generator = new LineupGenerator(Settings(), GameCatalog.CreateRegistry());
        var drawn = generator.Create(3, 4);
        var plan = generator.Create(3, 4, new MatchSetup(8, ["anthropic:claude-opus-5-5"], new Dictionary<string, string> { ["discussionSeconds"] = "60" }));

        Assert.Equal(8, plan.Seats.Count);
        Assert.Equal("anthropic:claude-opus-5-5", plan.Seats[0].Model);
        Assert.Equal("60", plan.Configuration.GetOption("discussionSeconds"));
        Assert.All(generator.Create(3, 4, new MatchSetup(Language: "EN")).Seats, s => Assert.Equal("en", s.Language));
        // Seats left to chance are drawn as without the setup.
        var shared = Math.Min(drawn.Seats.Count, plan.Seats.Count);
        Assert.Equal(drawn.Seats.Take(shared).Skip(1).Select(s => s.Model), plan.Seats.Take(shared).Skip(1).Select(s => s.Model));
    }

    [Fact]
    public void Same_seed_and_number_give_the_same_plan()
    {
        var generator = new LineupGenerator(Settings(), GameCatalog.CreateRegistry());
        Assert.Equal(ArenaJson.Serialize(generator.Create(1, 5)), ArenaJson.Serialize(generator.Create(1, 5)));
        Assert.NotEqual(ArenaJson.Serialize(generator.Create(1, 5)), ArenaJson.Serialize(generator.Create(1, 6)));
    }

    [Fact]
    public void Plans_respect_the_settings()
    {
        var generator = new LineupGenerator(Settings(), GameCatalog.CreateRegistry());
        var plans = Enumerable.Range(1, 300).Select(n => generator.Create(42, n)).ToList();

        Assert.All(plans, p => Assert.InRange(p.Seats.Count, 5, 9));
        Assert.All(plans, p => Assert.Equal(p.Seats.Count, p.Configuration.PlayerCount));
        Assert.All(plans, p => Assert.Equal("120", p.Configuration.GetOption("discussionSeconds")));
        Assert.All(plans, p => Assert.Single(p.Seats.Select(s => s.Language).Distinct()));
        Assert.All(plans.Where(p => p.Ranked), p => Assert.All(p.Seats, s => Assert.Equal(("neutral", "full"), (s.Personality, s.Memory))));

        var models = plans.SelectMany(p => p.Seats).GroupBy(s => s.Model).ToDictionary(g => g.Key, g => g.Count());
        Assert.Equal(["anthropic:claude-haiku-5-5", "random"], models.Keys.Order());
        Assert.InRange((double)models["anthropic:claude-haiku-5-5"] / models["random"], 2.4, 3.8);
        Assert.InRange(plans.Count(p => p.Ranked), 110, 190);
        Assert.Equal(5, plans.Select(p => p.Seats.Count).Distinct().Count());
        Assert.Equal(2, plans.Select(p => p.Seats[0].Language).Distinct().Count());
    }

    [Fact]
    public void Invalid_settings_are_refused()
    {
        Assert.Throws<InvalidOperationException>(() => new ArenaSettings().Validate());
        var settings = Settings();
        settings.MemoryModes = ["forever"];
        Assert.ThrowsAny<ArgumentException>(settings.Validate);
    }
}
