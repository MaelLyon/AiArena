using AiArena.Core.Agents;
using AiArena.Core.Games;
using AiArena.Games;
using AiArena.Orchestration;
using AiArena.Orchestration.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;

namespace AiArena.Orchestration.Tests;

/// <summary>An arena on an in-memory SQLite database that lives as long as this object.</summary>
internal sealed class TestArena : IDisposable
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    public TestArena(ArenaSettings? settings = null)
    {
        _connection.Open();
        var options = new DbContextOptionsBuilder<ArenaDbContext>().UseSqlite(_connection).Options;
        Contexts = new PooledDbContextFactory<ArenaDbContext>(options);
        Store = new MatchStore(Contexts);
        Store.EnsureCreatedAsync().GetAwaiter().GetResult();
        Settings = settings ?? Defaults();
    }

    public IDbContextFactory<ArenaDbContext> Contexts { get; }
    public MatchStore Store { get; }
    public ArenaSettings Settings { get; }
    public GameRegistry Registry { get; } = GameCatalog.CreateRegistry();

    public static ArenaSettings Defaults() => new()
    {
        Roster = [new RosterEntry { Model = "random" }],
        MinPlayers = 6,
        MaxPlayers = 8,
        Seed = 7,
        QueueSize = 2,
        Budget = new BudgetSettings { MonthlyUsd = 10m, MaxPerMatchUsd = 1m },
    };

    public ArenaOrchestrator Orchestrator(IAgentFactory? agents = null, IModelProbe? probe = null) => new(
        Store,
        new LineupGenerator(Settings, Registry),
        agents ?? new DelegateAgentFactory((_, seat, configuration) => new RandomAgent(configuration.Seed + (ulong)seat)),
        Registry,
        new BudgetGuard(Store, Settings, TimeProvider.System, NullLogger<BudgetGuard>.Instance),
        Settings,
        TimeProvider.System,
        NullLogger<ArenaOrchestrator>.Instance,
        probe: probe,
        games: GameCatalog.Modules);

    public void Dispose() => _connection.Dispose();
}

internal sealed class DelegateProbe(Func<string, string?> check) : IModelProbe
{
    public List<string> Checked { get; } = [];

    public Task<string?> CheckAsync(string model, CancellationToken ct)
    {
        lock (Checked)
            Checked.Add(model);
        return Task.FromResult(check(model));
    }
}

internal sealed class DelegateAgentFactory(Func<SeatPlan, int, GameConfiguration, IAgent> create) : IAgentFactory
{
    public IAgent Create(SeatPlan seat, int index, GameConfiguration configuration) => create(seat, index, configuration);
}

/// <summary>
/// Plays the same way for the same situation: "ready" in discussions, otherwise the first
/// allowed move on its first target. Optionally costs money and runs a hook before deciding.
/// </summary>
internal sealed class FirstChoiceAgent(string model = "first-choice", decimal cost = 0m, Action? beforeDecision = null) : IAgent
{
    public AgentDescriptor Descriptor { get; } = new("First", "Test", model);

    public Task<AgentDecision> DecideAsync(DecisionContext context, CancellationToken cancellationToken)
    {
        beforeDecision?.Invoke();
        cancellationToken.ThrowIfCancellationRequested();
        var options = context.Request.Options;
        var option = options.FirstOrDefault(o => o.Kind == "ready") ?? options[0];
        var action = new GameAction(context.Player, option.Kind,
            option.RequiresTarget ? option.ValidTargets[0] : null,
            option.Text == TextRequirement.Required ? "ok" : null);
        var usage = cost > 0 ? new ModelUsage(100, 10, 0, 0, cost, 1) : null;
        return Task.FromResult(new AgentDecision(action, "Premier choix.", usage));
    }
}
