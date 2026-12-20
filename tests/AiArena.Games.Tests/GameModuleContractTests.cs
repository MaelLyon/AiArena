using AiArena.Core.Agents;
using AiArena.Core.Games;
using AiArena.Core.Matches;

namespace AiArena.Games.Tests;

/// <summary>
/// What every game must guarantee to the arena. Each module listed in <see cref="GameCatalog"/>
/// runs through these tests: a new game is checked without writing anything here.
/// </summary>
public class GameModuleContractTests
{
    public static TheoryData<string> GameTypes()
    {
        var data = new TheoryData<string>();
        foreach (var module in GameCatalog.Modules.All)
            data.Add(module.Definition.GameType);
        return data;
    }

    private static IGameModule Module(string gameType) => GameCatalog.Modules.Get(gameType);

    private static IReadOnlyList<IAgent> RandomAgents(int players, ulong seed) =>
        Enumerable.Range(0, players).Select(p => (IAgent)new RandomAgent(seed * 100 + (ulong)p)).ToList();

    private static IEnumerable<int> PlayerCounts(IGameDefinition definition) =>
        Enumerable.Range(definition.MinPlayers, definition.MaxPlayers - definition.MinPlayers + 1);

    [Theory]
    [MemberData(nameof(GameTypes))]
    public void The_module_parts_agree_on_the_game_type(string gameType)
    {
        var module = Module(gameType);

        Assert.Equal(gameType, module.Definition.GameType);
        Assert.Equal(gameType, module.CreatePrompter().GameType, ignoreCase: true);
        Assert.InRange(module.Definition.MinPlayers, 2, module.Definition.MaxPlayers);
    }

    [Theory]
    [MemberData(nameof(GameTypes))]
    public void Every_seat_has_its_own_name(string gameType)
    {
        var module = Module(gameType);
        var names = Enumerable.Range(0, module.Definition.MaxPlayers).Select(module.SeatName).ToList();

        Assert.All(names, name => Assert.False(string.IsNullOrWhiteSpace(name)));
        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Theory]
    [MemberData(nameof(GameTypes))]
    public async Task Random_players_always_finish_and_the_match_replays_identically(string gameType)
    {
        var definition = Module(gameType).Definition;
        var runner = new MatchRunner();
        foreach (var players in PlayerCounts(definition))
        {
            for (ulong seed = 1; seed <= 5; seed++)
            {
                var configuration = new GameConfiguration(gameType, players, seed, new Dictionary<string, string>());
                var record = await runner.RunAsync(definition.Create(configuration), RandomAgents(players, seed));

                Assert.NotNull(record.Result);
                Assert.True(MatchReplayer.Verify(definition, ArenaJson.Deserialize<MatchRecord>(ArenaJson.Serialize(record))),
                    $"Replay mismatch: {gameType}, players={players}, seed={seed}");
            }
        }
    }

    [Theory]
    [MemberData(nameof(GameTypes))]
    public void The_fallback_action_is_always_valid(string gameType)
    {
        var definition = Module(gameType).Definition;
        var configuration = new GameConfiguration(gameType, definition.MaxPlayers, 3, new Dictionary<string, string>());
        var engine = definition.Create(configuration);
        for (var turns = 0; !engine.IsOver; turns++)
        {
            Assert.True(turns < 20_000, $"{gameType} does not end on fallback actions.");
            foreach (var request in engine.PendingDecisions.ToList())
            {
                var fallback = engine.CreateFallbackAction(request);
                Assert.True(engine.Validate(fallback).IsValid, $"Invalid fallback for {request.Kind}.");
                engine.Apply(fallback);
            }
        }
    }

    [Theory]
    [MemberData(nameof(GameTypes))]
    public async Task A_bet_fits_the_platform_and_its_winner_is_one_of_its_answers(string gameType)
    {
        var module = Module(gameType);
        var definition = module.Definition;
        var runner = new MatchRunner();
        foreach (var players in PlayerCounts(definition))
        {
            for (ulong seed = 1; seed <= 5; seed++)
            {
                var configuration = new GameConfiguration(gameType, players, seed, new Dictionary<string, string>());
                var record = await runner.RunAsync(definition.Create(configuration), RandomAgents(players, seed));
                foreach (var language in new[] { "fr", "en" })
                {
                    if (module.Bet(configuration, language) is not { } bet)
                        continue;
                    Assert.InRange(bet.Title.Length, 1, BetProposal.MaxTitleLength);
                    Assert.InRange(bet.Outcomes.Count, BetProposal.MinOutcomes, BetProposal.MaxOutcomes);
                    Assert.All(bet.Outcomes, o => Assert.InRange(o.Label.Length, 1, BetProposal.MaxLabelLength));
                    Assert.Equal(bet.Outcomes.Count, bet.Outcomes.Select(o => o.Id).Distinct().Count());
                    Assert.Equal(bet.Outcomes.Count, bet.Outcomes.Select(o => o.Label).Distinct().Count());
                    if (module.BetWinner(configuration, record.Result!.Outcome) is { } winner)
                        Assert.Contains(winner, bet.Outcomes.Select(o => o.Id));
                }
            }
        }
    }

    [Fact]
    public void A_game_assembly_references_no_other_game()
    {
        var gameAssemblies = GameCatalog.Modules.All.Select(m => m.GetType().Assembly).ToList();
        foreach (var assembly in gameAssemblies)
        {
            var references = assembly.GetReferencedAssemblies().Select(r => r.Name).ToHashSet();
            foreach (var other in gameAssemblies.Where(a => a != assembly))
                Assert.DoesNotContain(other.GetName().Name, references);
            Assert.DoesNotContain("AiArena.Games", references);
            Assert.DoesNotContain("AiArena.Orchestration", references);
        }
    }
}
