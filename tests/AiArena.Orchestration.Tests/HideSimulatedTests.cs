using AiArena.Core.Matches;
using AiArena.Orchestration.Persistence;

namespace AiArena.Orchestration.Tests;

public class HideSimulatedTests
{
    [Fact]
    public async Task Matches_with_simulated_players_are_kept_but_never_shown()
    {
        using var arena = new TestArena();
        Assert.Equal(CycleOutcome.Completed, await arena.Orchestrator().RunCycleAsync());
        var shown = arena.Store;
        var hidden = new MatchStore(arena.Contexts) { HideSimulated = true };
        var match = (await shown.ListAsync(MatchStatus.Completed, 1, newestFirst: true))[0];

        Assert.True(shown.IsVisible(match));
        Assert.False(hidden.IsVisible(match));
        Assert.Empty(await hidden.ListAsync(MatchStatus.Completed, 10, newestFirst: true));
        Assert.Empty(await hidden.ListUnbroadcastAsync(10));
        Assert.Equal(0, await hidden.CountUnbroadcastAsync());
        Assert.Null(await hidden.NextToBroadcastAsync(replayWhenIdle: true));
        Assert.Empty(await hidden.ModelStatsAsync());
        Assert.NotNull(await hidden.GetAsync(match.Id));
    }
}
