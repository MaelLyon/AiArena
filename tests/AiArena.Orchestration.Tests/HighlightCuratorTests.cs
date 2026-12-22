using AiArena.Core.Agents;
using AiArena.Core.Agents.Llm;
using AiArena.Games;
using AiArena.Orchestration.Highlights;
using AiArena.Orchestration.Persistence;
using AiArena.Providers;
using Microsoft.Extensions.Logging.Abstractions;

namespace AiArena.Orchestration.Tests;

/// <summary>A model that answers what the test says, and remembers what it read.</summary>
internal sealed class ScriptedModel(Func<ChatRequest, string> answer, decimal cost = 0.002m) : IChatModel
{
    public List<ChatRequest> Requests { get; } = [];
    public string Provider => "test";
    public string Model => "scripted";

    public Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        return Task.FromResult(new ChatResponse(answer(request), new ModelUsage(1000, 200, CostUsd: cost, Calls: 1), Model));
    }
}

public class HighlightCuratorTests
{
    private static HighlightCurator Curator(TestArena arena, IChatModel model) => new(arena.Contexts, arena.Store, GameCatalog.Modules,
        new ChatModelFactory(new HttpClient(), PricingCatalog.CreateDefault()),
        new BudgetGuard(arena.Store, arena.Settings, TimeProvider.System, NullLogger<BudgetGuard>.Instance),
        new CuratorSettings { Model = "test:scripted" }, arena.Settings, TimeProvider.System, NullLogger<HighlightCurator>.Instance, _ => model);

    [Fact]
    public void Only_real_lines_are_kept_once_each_within_limits()
    {
        var answer = """
            Here: {"moments":[
              {"line":12,"lines":["10","D3","D99","12"],"setup":"Bruno est un loup.","title":"Le loup se trahit","caption":"Il fallait se taire.","why":"aveu"},
              {"line":999,"lines":[],"setup":"","title":"Inventé","caption":"","why":""},
              {"line":12,"lines":[],"setup":"","title":"Encore","caption":"","why":""},
              {"line":30,"lines":[],"setup":"","title":"","caption":"","why":""},
              {"line":40,"lines":["D3"],"setup":"","title":"Un titre beaucoup trop long pour tenir sur la vidéo verticale sans déborder de partout","caption":"ok","why":"x"}]}
            """;
        var events = new HashSet<int> { 10, 12, 30, 40 };
        var labels = new HashSet<string> { "10", "12", "30", "40", "D3" };

        var moments = HighlightCurator.Parse(answer, events, labels, 3);

        Assert.Equal([12, 40], moments.Select(m => m.Sequence));
        Assert.Equal("Le loup se trahit", moments[0].Title);
        Assert.Equal(["10", "D3", "12"], moments[0].Lines);
        Assert.Equal("Bruno est un loup.", moments[0].Setup);
        Assert.Null(moments[1].Setup);
        Assert.InRange(moments[1].Title.Length, 1, HighlightCurator.MaxTitle);
        Assert.Empty(HighlightCurator.Parse("no json", events, labels, 3));
    }

    [Fact]
    public async Task A_played_match_gets_its_moments_once_and_the_call_counts_in_the_budget()
    {
        using var arena = new TestArena();
        Assert.Equal(CycleOutcome.Completed, await arena.Orchestrator().RunCycleAsync());
        var match = (await arena.Store.ListAsync(MatchStatus.Completed, 1, newestFirst: true))[0];
        var record = (await arena.Store.LoadRecordAsync(match.Id))!;
        var death = record.Events.First(e => e.Type is "player_eliminated" or "player_killed");
        var model = new ScriptedModel(_ => $$"""{"moments":[{"line":{{death.Sequence}},"title":"Coup de théâtre","caption":"Personne ne l'a vu venir.","why":"mort"}]}""");
        var curator = Curator(arena, model);
        var before = await arena.Store.SpentSinceAsync(DateTime.UtcNow.AddHours(-1));

        Assert.True(await curator.CurateNextAsync(default));
        Assert.False(await curator.CurateNextAsync(default));

        var moments = (await curator.MomentsAsync([match.Id]))[match.Id];
        Assert.Equal(new CuratedMoment(death.Sequence, "Coup de théâtre", "Personne ne l'a vu venir.", "mort"), Assert.Single(moments));
        Assert.Single(model.Requests);
        // The model read the whole match, numbered, with the roles.
        var transcript = model.Requests[0].Context[0];
        Assert.Contains($"{death.Sequence} [", transcript);
        Assert.Contains("Players:", transcript);
        Assert.Equal(before + 0.002m, await arena.Store.SpentSinceAsync(DateTime.UtcNow.AddHours(-1)));
    }

    [Fact]
    public async Task A_failed_pick_is_kept_and_the_rules_pick_instead()
    {
        using var arena = new TestArena();
        Assert.Equal(CycleOutcome.Completed, await arena.Orchestrator().RunCycleAsync());
        var match = (await arena.Store.ListAsync(MatchStatus.Completed, 1, newestFirst: true))[0];
        var curator = Curator(arena, new ScriptedModel(_ => throw new HttpRequestException("down")));

        Assert.True(await curator.CurateNextAsync(default));

        Assert.False(await curator.CurateNextAsync(default));
        Assert.Empty(await curator.MomentsAsync([match.Id]));
    }

    [Fact]
    public async Task A_script_quotes_its_scene_from_the_match_word_for_word()
    {
        using var arena = new TestArena();
        Assert.Equal(CycleOutcome.Completed, await arena.Orchestrator().RunCycleAsync());
        var match = (await arena.Store.ListAsync(MatchStatus.Completed, 1, newestFirst: true))[0];
        var record = (await arena.Store.LoadRecordAsync(match.Id))!;
        var votes = record.Events.Where(e => e.Type == "vote_cast").Take(2).ToList();
        var death = record.Events.First(e => e.Type == "player_eliminated" && e.Sequence > votes[^1].Sequence);
        var scene = string.Join(",", votes.Select(v => $"\"{v.Sequence}\""));
        var model = new ScriptedModel(_ => $$"""
            {"moments":[
              {"line":{{death.Sequence}},"lines":[{{scene}},"{{death.Sequence}}"],"setup":"Le village hésite.","title":"Le vote","caption":"À vous.","why":"vote"},
              {"line":{{votes[0].Sequence}},"lines":[],"setup":"","title":"Sans scène","caption":"","why":""}]}
            """);
        var curator = Curator(arena, model);
        Assert.True(await curator.CurateNextAsync(default));

        var scripts = await curator.ScriptsAsync(7);

        var best = scripts.Single(s => s.Rank == 1);
        Assert.Equal("Le vote", best.Title);
        Assert.Equal("Le village hésite.", best.Setup);
        Assert.Equal([.. votes.Select(v => v.Sequence.ToString()), death.Sequence.ToString()], best.Lines.Select(l => l.Label));
        Assert.Equal(death.Sequence.ToString(), best.Moment);
        var vote = best.Lines[0];
        Assert.Equal("vote_cast", vote.Kind);
        Assert.Equal(GameCatalog.SeatName("werewolf", votes[0].Actor!.Value), vote.Speaker);
        Assert.Equal(GameCatalog.SeatName("werewolf", votes[0].Target!.Value), vote.Target);
        Assert.NotNull(best.Lines[^1].TargetRole);
        // No scene from the model: the last messages before the moment, and the moment.
        var second = scripts.Single(s => s.Rank == 2);
        Assert.Equal(votes[0].Sequence.ToString(), second.Lines[^1].Label);
        Assert.All(second.Lines.SkipLast(1), l => Assert.NotNull(l.Text));
        Assert.True(await curator.ForgetAsync(match.Id));
        Assert.Empty(await curator.ScriptsAsync(7));
    }
}
