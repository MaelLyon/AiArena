using AiArena.Orchestration;
using AiArena.Orchestration.Persistence;

namespace AiArena.Orchestration.Tests;

public class ModelProbeTests
{
    [Fact]
    public async Task A_match_with_a_model_that_does_not_answer_is_blocked_before_it_starts()
    {
        var settings = TestArena.Defaults();
        settings.Roster = [new RosterEntry { Model = "test:gone" }];
        using var arena = new TestArena(settings);
        var probe = new DelegateProbe(m => m == "test:gone" ? "test returned 404: model retired" : null);

        Assert.Equal(CycleOutcome.Failed, await arena.Orchestrator(probe: probe).RunCycleAsync());

        Assert.Contains("test:gone", probe.Checked);
        Assert.Equal(1, await arena.Store.CountAsync(MatchStatus.Failed));
        Assert.Equal(0, await arena.Store.CountAsync(MatchStatus.Completed));
    }

    [Fact]
    public async Task A_requested_match_with_a_model_that_does_not_answer_is_refused_with_the_reason()
    {
        var settings = TestArena.Defaults();
        settings.StartMode = "on-demand";
        settings.Roster = [new RosterEntry { Model = "test:gone" }];
        using var arena = new TestArena(settings);
        var probe = new DelegateProbe(_ => "pas de réponse en 45 s");

        var result = await arena.Orchestrator(probe: probe).RequestMatchAsync();

        Assert.False(result.Accepted);
        Assert.Contains("test:gone", result.Message);
        Assert.Contains("pas de réponse", result.Message);
        Assert.Equal(0, await arena.Store.CountAsync(MatchStatus.Scheduled));
    }

    [Fact]
    public async Task Simulated_seats_are_not_probed_and_answering_models_play()
    {
        using var arena = new TestArena();
        var probe = new DelegateProbe(_ => "should not be asked");

        Assert.Equal(CycleOutcome.Completed, await arena.Orchestrator(probe: probe).RunCycleAsync());
        Assert.Empty(probe.Checked);
    }
}
