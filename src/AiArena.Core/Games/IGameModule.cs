using AiArena.Core.Agents;
using AiArena.Core.Agents.Llm;
using AiArena.Core.Evals;
using AiArena.Core.Matches;

namespace AiArena.Core.Games;

/// <summary>
/// Everything the arena needs to know about one game. A game lives in its own assembly that
/// only references AiArena.Core, so a game can never reach into another one; the arena only
/// sees it through this contract.
/// </summary>
public interface IGameModule
{
    /// <summary>Rules: player limits and the engine.</summary>
    IGameDefinition Definition { get; }

    /// <summary>Turns the game into prompts for the models, and their answers back into actions.</summary>
    IGamePrompter CreatePrompter();

    /// <summary>Display name of a seat, the same one the players use in their prompts.</summary>
    string SeatName(int seat);

    /// <summary>
    /// Options an administrator may change for one match (the cast, not the pace). Other
    /// options only come from the configuration.
    /// </summary>
    IReadOnlySet<string> SetupOptions { get; }

    /// <summary>
    /// What spectators may bet on in a match with this configuration, written in the language
    /// given ("fr", "en"...). Null: no bet for this match.
    /// </summary>
    BetProposal? Bet(GameConfiguration configuration, string language) => null;

    /// <summary>
    /// The winning answer (a <see cref="BetOutcome.Id"/>) for a match that ended with this
    /// outcome (<see cref="GameResult.Outcome"/>). Null: no answer won, the bets are refunded.
    /// </summary>
    string? BetWinner(GameConfiguration configuration, string outcome) => null;

    /// <summary>
    /// A moment worth a clip (a death, the end of the match), as a short title in this
    /// language, or null. The site clips the stream when the video shows it. Default: none.
    /// </summary>
    Highlight? Highlight(GameEvent gameEvent, string language) => null;

    /// <summary>
    /// Setup options spectators may ask for in a coming match (an extra role...): option key,
    /// set to "true", and its name in this language. Default: none.
    /// </summary>
    IReadOnlyDictionary<string, string> WishOptions(string language) => new Dictionary<string, string>();

    /// <summary>
    /// Short bets spectators could take now, during a match: <paramref name="events"/> are
    /// every event known (aired and to come), the first <paramref name="aired"/> of them
    /// already on screen. Each settles at a later event. Only what spectators know at that
    /// point may shape a question; the site picks one at random. Default: none.
    /// </summary>
    IReadOnlyList<SideBet> SideBets(GameConfiguration configuration, IReadOnlyList<GameEvent> events, int aired, string language, Random random) => [];

    /// <summary>
    /// For spectators: how long an event stays on screen when its time may move to spread the
    /// players' messages evenly, or null when it must keep its time (a phase change, a vote...).
    /// Default: every event keeps its time.
    /// </summary>
    TimeSpan? ReadingTime(GameEvent gameEvent) => null;

    /// <summary>
    /// The game's own behaviour indicators for a finished match, computed by code from its
    /// record (no model call). Only occasions a seat actually had are returned; the indicators
    /// every game shares (invalid answers, tokens, latency) come from <see cref="DecisionMetrics"/>.
    /// Default: none.
    /// </summary>
    IReadOnlyList<SeatMetric> Behavior(MatchRecord record) => [];

    /// <summary>
    /// Version of <see cref="Behavior"/>'s definitions, below 1000. Raise it with any change to
    /// what they count: matches computed with an earlier version are computed again at start.
    /// </summary>
    int BehaviorVersion => 0;

    /// <summary>
    /// Indicators of <see cref="Behavior"/> that are plain mistakes (playing against one's own
    /// side), not a style: reports pool them into one error rate, where lower is better.
    /// </summary>
    IReadOnlyCollection<string> BehaviorMistakes => [];

    /// <summary>
    /// A first guess at the right answer to a frozen decision, for the administrator to check
    /// (only when the game's rules leave little doubt, e.g. the Seer facing a werewolf she
    /// unmasked). Null: no guess, the administrator writes it.
    /// </summary>
    ScenarioExpectation? SuggestExpectation(DecisionContext context) => null;
}

/// <summary>The games the arena can play, looked up by game type.</summary>
public sealed class GameModuleCatalog
{
    private readonly Dictionary<string, IGameModule> _modules = new(StringComparer.OrdinalIgnoreCase);

    public GameModuleCatalog(IEnumerable<IGameModule> modules)
    {
        foreach (var module in modules)
            _modules.Add(module.Definition.GameType, module);
    }

    public IReadOnlyCollection<IGameModule> All => _modules.Values;

    public IGameModule Get(string gameType) =>
        _modules.TryGetValue(gameType, out var module)
            ? module
            : throw new KeyNotFoundException($"Unknown game type '{gameType}'.");

    /// <summary>The module of a game type, or null when none is known.</summary>
    public IGameModule? Find(string gameType) => _modules.GetValueOrDefault(gameType);

    public GameRegistry CreateRegistry() => new(_modules.Values.Select(m => m.Definition));
}
