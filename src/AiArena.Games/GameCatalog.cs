using AiArena.Core.Agents.Llm;
using AiArena.Core.Games;
using AiArena.Games.Werewolf;

namespace AiArena.Games;

/// <summary>
/// The only place that lists the games. Adding a game: create AiArena.Games.&lt;Name&gt; (it
/// references AiArena.Core only), implement <see cref="IGameModule"/>, add it here.
/// </summary>
public static class GameCatalog
{
    public static GameModuleCatalog Modules { get; } = new([new WerewolfModule()]);

    public static GameRegistry CreateRegistry() => Modules.CreateRegistry();

    /// <summary>Display name of a seat, the same one the players use in their prompts.</summary>
    public static string SeatName(string gameType, int seat) => Modules.Get(gameType).SeatName(seat);

    public static IGamePrompter CreatePrompter(string gameType) => Modules.Get(gameType).CreatePrompter();
}
