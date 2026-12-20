namespace AiArena.Core.Games;

/// <summary>
/// Rules of one game instance. The engine never calls an AI: it exposes the decisions it is
/// waiting for, validates and applies actions, and emits events. All randomness comes from
/// the configuration seed, so applying the same actions always produces the same events.
/// </summary>
public interface IGameEngine
{
    GameConfiguration Configuration { get; }

    IReadOnlyList<GameEvent> Events { get; }

    /// <summary>Current virtual time in milliseconds since the start of the game.</summary>
    long ClockMs { get; }

    /// <summary>
    /// Decisions still expected before the game can advance. Several entries mean the
    /// decisions are simultaneous: none of them sees the others' choices.
    /// </summary>
    IReadOnlyList<DecisionRequest> PendingDecisions { get; }

    GameResult? Result { get; }

    ValidationResult Validate(GameAction action);

    /// <summary>Applies a valid action. Throws <see cref="InvalidGameActionException"/> otherwise.</summary>
    void Apply(GameAction action);

    /// <summary>Safe action used when an agent fails, times out or keeps answering invalid moves.</summary>
    GameAction CreateFallbackAction(DecisionRequest request);

    /// <summary>Game-specific private information a player knows (e.g. its role).</summary>
    IReadOnlyDictionary<string, string> GetPrivateState(int player);
}

public static class GameEngineExtensions
{
    extension(IGameEngine engine)
    {
        public bool IsOver => engine.Result is not null;

        public IEnumerable<GameEvent> EventsVisibleTo(int player) => engine.Events.Where(e => e.IsVisibleTo(player));
    }
}

public interface IGameDefinition
{
    string GameType { get; }

    string DisplayName { get; }

    int MinPlayers { get; }

    int MaxPlayers { get; }

    IGameEngine Create(GameConfiguration configuration);
}

public sealed class GameRegistry
{
    private readonly Dictionary<string, IGameDefinition> _definitions = new(StringComparer.OrdinalIgnoreCase);

    public GameRegistry(IEnumerable<IGameDefinition> definitions)
    {
        foreach (var definition in definitions)
            _definitions.Add(definition.GameType, definition);
    }

    public IReadOnlyCollection<IGameDefinition> All => _definitions.Values;

    public IGameDefinition Get(string gameType) =>
        _definitions.TryGetValue(gameType, out var definition)
            ? definition
            : throw new KeyNotFoundException($"Unknown game type '{gameType}'.");
}
