using AiArena.Orchestration;

namespace AiArena.Orchestration.Tests;

public class BudgetLimitsTests
{
    [Fact]
    public async Task Saved_caps_apply_at_once_and_survive_a_restart()
    {
        using var arena = new TestArena();
        var limits = new BudgetLimitsService(arena.Settings, arena.Contexts, arena.Store);

        Assert.Null(await limits.SaveAsync(new BudgetLimits(12m, 3m, 0.75m), DateTime.UtcNow));
        Assert.Equal((12m, (decimal?)3m, 0.75m), (arena.Settings.Budget.MonthlyUsd, arena.Settings.Budget.DailyUsd, arena.Settings.Budget.MaxPerMatchUsd));

        // A new process starts from the configuration, then loads the saved caps.
        arena.Settings.Budget = new BudgetSettings();
        await new BudgetLimitsService(arena.Settings, arena.Contexts, arena.Store).LoadAsync();
        Assert.Equal(0.75m, arena.Settings.Budget.MaxPerMatchUsd);
        Assert.Equal(3m, arena.Settings.Budget.DailyUsd);
    }

    [Theory]
    [InlineData(-1, null, 0.5)]
    [InlineData(10, 11.0, 0.5)]
    [InlineData(10, null, 0)]
    [InlineData(10, null, 25)]
    public async Task Invalid_caps_are_refused_and_change_nothing(decimal month, double? day, decimal match)
    {
        using var arena = new TestArena();
        var before = arena.Settings.Budget.MaxPerMatchUsd;
        var limits = new BudgetLimitsService(arena.Settings, arena.Contexts, arena.Store);

        Assert.NotNull(await limits.SaveAsync(new BudgetLimits(month, (decimal?)day, match), DateTime.UtcNow));
        Assert.Equal(before, arena.Settings.Budget.MaxPerMatchUsd);
    }
}
