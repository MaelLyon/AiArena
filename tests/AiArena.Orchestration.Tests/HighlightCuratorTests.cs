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
              {"line":12,"title":"Le loup se trahit","caption":"Il fallait se taire.","why":"aveu"},
              {"line":999,"title":"Inventé","caption":"","why":""},
              {"line":12,"title":"Encore","caption":"","why":""},
              {"line":30,"title":"","caption":"","why":""},
              {"line":40,"title":"Un titre beaucoup trop long pour tenir sur la vidéo verticale sans déborder de partout","caption":"ok","why":"x"}]}
            """;

        var moments = HighlightCurator.Parse(answer, new HashSet<int> { 12, 30, 40 }, 3);

        Assert.Equal([12, 40], moments.Select(m => m.Sequence));
        Assert.Equal("Le loup se trahit", moments[0].Title);
        Assert.InRange(moments[1].Title.Length, 1, HighlightCurator.MaxTitle);
        Assert.Empty(HighlightCurator.Parse("no json", new HashSet<int> { 1 }, 3));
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
    public void The_shorts_library_serves_only_its_own_files()
    {
        var folder = Directory.CreateTempSubdirectory("shorts").FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(folder, "partie-3-12.mp4"), [1, 2, 3]);
            File.WriteAllText(Path.Combine(folder, "partie-3-12.txt"), "Coup de théâtre (partie #3)\n\nLégende");
            File.WriteAllText(Path.Combine(folder, "secret.json"), "{}");
            var library = new ShortsLibrary(new ShortsSettings { Directory = folder });

            var short_ = Assert.Single(library.List());
            Assert.Equal("Coup de théâtre (partie #3)", short_.Title);
            Assert.NotNull(library.PathOf("partie-3-12.mp4"));
            Assert.NotNull(library.PathOf("partie-3-12.txt"));
            Assert.Null(library.PathOf("secret.json"));
            Assert.Null(library.PathOf("../partie-3-12.mp4"));
            Assert.Null(library.PathOf("missing.mp4"));
            Assert.Empty(new ShortsLibrary(new ShortsSettings { Directory = Path.Combine(folder, "none") }).List());
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
