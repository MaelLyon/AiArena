using AiArena.Core.Matches;
using AiArena.Games.Werewolf;
using AiArena.Orchestration.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AiArena.Orchestration.Tests;

public class BehaviorStatsTests
{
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
        Assert.Equal(0, await arena.Store.BackfillBehaviorAsync(_ => []));
    }
}
