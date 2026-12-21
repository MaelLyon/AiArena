using AiArena.Core.Matches;
using AiArena.Games.Werewolf;
using AiArena.Orchestration.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AiArena.Orchestration.Tests;

public class BehaviorStatsTests
{
    private static int Current => BehaviorMetrics.VersionOf(AiArena.Games.GameCatalog.Modules.Find(WerewolfDefinition.Type));

    [Fact]
    public async Task A_finished_match_gives_its_models_behaviour_indicators_by_model_and_by_role()
    {
        using var arena = new TestArena();
        var orchestrator = arena.Orchestrator();
        Assert.Equal(CycleOutcome.Completed, await orchestrator.RunCycleAsync());
        Assert.Equal(CycleOutcome.Completed, await orchestrator.RunCycleAsync());

        var stats = await arena.Store.BehaviorStatsAsync(new StatsFilter(), DecisionMetrics.Keys);
        var byModel = stats.Where(s => s.Role is null).ToList();
        Assert.All(byModel, s => Assert.Equal(MatchStore.SimulatedModel, s.Model));
        Assert.All(DecisionMetrics.Keys, key => Assert.Contains(byModel, s => s.Key == key));
        // Seats that decided something: a villager killed on the first night never did.
        var seats = (await arena.Store.ModelStatsAsync()).Single().Games;
        Assert.InRange(byModel.Single(s => s.Key == DecisionMetrics.Fallback).Games, seats - 2, seats);
        Assert.Contains(byModel, s => s.Key == WerewolfBehavior.DoctorSelfProtect);

        // By role: only the indicators every game shares, and they add up to the model's.
        var byRole = stats.Where(s => s.Role is not null).ToList();
        Assert.All(byRole, s => Assert.Contains(s.Key, DecisionMetrics.Keys));
        Assert.Equal(byModel.Single(s => s.Key == DecisionMetrics.Fallback).Opportunities,
            byRole.Where(s => s.Key == DecisionMetrics.Fallback).Sum(s => s.Opportunities));

        // The leaderboard's filters apply.
        Assert.Empty(await arena.Store.BehaviorStatsAsync(new StatsFilter(Language: "xx")));
    }

    [Fact]
    public async Task Matches_played_before_the_indicators_get_them_once()
    {
        using var arena = new TestArena();
        var orchestrator = arena.Orchestrator();
        Assert.Equal(CycleOutcome.Completed, await orchestrator.RunCycleAsync());
        var before = await arena.Store.BehaviorStatsAsync(new StatsFilter(), DecisionMetrics.Keys);

        await using (var db = await arena.Contexts.CreateDbContextAsync())
            await db.Seats.ExecuteUpdateAsync(s => s.SetProperty(x => x.BehaviorJson, (string?)null));
        Assert.Empty(await arena.Store.BehaviorStatsAsync());

        await orchestrator.BackfillBehaviorAsync(CancellationToken.None);
        Assert.Equal(before, await arena.Store.BehaviorStatsAsync(new StatsFilter(), DecisionMetrics.Keys));
        Assert.Equal(0, await arena.Store.BackfillBehaviorAsync(_ => Current, _ => []));
    }

    [Fact]
    public async Task The_decisions_behind_an_indicator_can_be_listed_and_opened()
    {
        using var arena = new TestArena();
        var orchestrator = arena.Orchestrator();
        Assert.Equal(CycleOutcome.Completed, await orchestrator.RunCycleAsync());
        Assert.Equal(CycleOutcome.Completed, await orchestrator.RunCycleAsync());
        var key = WerewolfBehavior.DoctorSelfProtect;
        var stat = (await arena.Store.BehaviorStatsAsync()).Single(s => s.Key == key);

        var all = await arena.Store.BehaviorCasesAsync(key, null, null, 500, AiArena.Games.GameCatalog.SeatName);
        Assert.Equal(stat.Opportunities, all.Total);
        Assert.Equal(0, all.SeatsWithoutReferences);
        Assert.All(all.Cases, c => Assert.Equal("protect", c.Kind));
        Assert.All(all.Cases, c => Assert.Equal(c.Occurred, c.Target == c.Seat));
        Assert.All(all.Cases, c => Assert.Equal("Doctor", c.Role));
        // Newest match first.
        Assert.Equal(all.Cases.Select(c => c.Number).OrderByDescending(n => n), all.Cases.Select(c => c.Number));

        var occurred = await arena.Store.BehaviorCasesAsync(key, null, true, 500, AiArena.Games.GameCatalog.SeatName);
        var notOccurred = await arena.Store.BehaviorCasesAsync(key, null, false, 500, AiArena.Games.GameCatalog.SeatName);
        Assert.Equal(stat.Value, occurred.Total);
        Assert.Equal(all.Total, occurred.Total + notOccurred.Total);
        Assert.Single((await arena.Store.BehaviorCasesAsync(key, null, null, 1, AiArena.Games.GameCatalog.SeatName)).Cases);

        // The case is the recorded decision, so the replay can open at it.
        var first = all.Cases[0];
        var record = await arena.Store.LoadRecordAsync(first.MatchId);
        Assert.Equal(first.Target, record!.Actions[first.Action].Action.Target);
    }

    [Fact]
    public async Task Seats_computed_before_references_are_counted_but_not_listed()
    {
        using var arena = new TestArena();
        Assert.Equal(CycleOutcome.Completed, await arena.Orchestrator().RunCycleAsync());
        await using (var db = await arena.Contexts.CreateDbContextAsync())
            await db.Seats.ExecuteUpdateAsync(s => s.SetProperty(x => x.BehaviorJson, x => x.BehaviorJson!.Replace("\"occasions\"", "\"old\"")));

        var cases = await arena.Store.BehaviorCasesAsync(DecisionMetrics.Fallback, null, null, 100, AiArena.Games.GameCatalog.SeatName);
        Assert.Equal(0, cases.Total);
        Assert.True(cases.SeatsWithoutReferences > 0);
    }

    [Fact]
    public async Task Matches_are_computed_again_only_when_the_definitions_version_changes()
    {
        using var arena = new TestArena();
        Assert.Equal(CycleOutcome.Completed, await arena.Orchestrator().RunCycleAsync());
        var computed = 0;
        IReadOnlyList<SeatMetric> Count(MatchRecord record) { computed++; return BehaviorMetrics.Of(record, AiArena.Games.GameCatalog.Modules.Find(record.Configuration.GameType)); }

        // Up to date: nothing to do.
        Assert.Equal(0, await arena.Store.BackfillBehaviorAsync(_ => Current, Count));
        Assert.Equal(0, computed);

        // A definition changed: computed again once, then up to date with the new version.
        Assert.Equal(1, await arena.Store.BackfillBehaviorAsync(_ => Current + 1, Count));
        Assert.Equal(1, computed);
        Assert.Equal(0, await arena.Store.BackfillBehaviorAsync(_ => Current + 1, Count));
        await using var db = await arena.Contexts.CreateDbContextAsync();
        Assert.All(await db.Seats.Where(s => db.Matches.Any(m => m.Id == s.MatchId && m.Status == MatchStatus.Completed)).ToListAsync(),
            s => Assert.Equal(Current + 1, s.BehaviorVersion));
    }

    [Fact]
    public async Task Seats_from_the_first_version_get_their_references_at_start()
    {
        using var arena = new TestArena();
        var orchestrator = arena.Orchestrator();
        Assert.Equal(CycleOutcome.Completed, await orchestrator.RunCycleAsync());
        var before = await arena.Store.BehaviorStatsAsync(new StatsFilter(), DecisionMetrics.Keys);

        // As the first version stored them: totals only, no version.
        await using (var db = await arena.Contexts.CreateDbContextAsync())
            await db.Seats.ExecuteUpdateAsync(s => s
                .SetProperty(x => x.BehaviorJson, x => x.BehaviorJson!.Replace("\"occasions\"", "\"old\""))
                .SetProperty(x => x.BehaviorVersion, 0));
        Assert.Equal(0, (await arena.Store.BehaviorCasesAsync(WerewolfBehavior.DoctorSelfProtect, null, null, 100, AiArena.Games.GameCatalog.SeatName)).Total);

        await orchestrator.BackfillBehaviorAsync(CancellationToken.None);

        var cases = await arena.Store.BehaviorCasesAsync(WerewolfBehavior.DoctorSelfProtect, null, null, 100, AiArena.Games.GameCatalog.SeatName);
        Assert.True(cases.Total > 0);
        Assert.Equal(0, cases.SeatsWithoutReferences);
        // Same definitions, same transcripts: the same figures.
        Assert.Equal(before, await arena.Store.BehaviorStatsAsync(new StatsFilter(), DecisionMetrics.Keys));
    }
}
