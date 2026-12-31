namespace AiArena.Core.Games;

/// <summary>One input of the network that measures who wants to speak.</summary>
/// <param name="Effect">"up" makes a player want to speak, "down" holds them back.</param>
/// <param name="Importance">Default weight of the signal, 0.05 to 1.</param>
/// <param name="Reason">Told to a player given the floor because of it; null when it would reveal something about others.</param>
public sealed record FloorSignal(string Name, string Effect, double Importance, string? Reason = null);

/// <param name="Values">One value from 0 to 1 per signal, in the order of <see cref="FloorRequest.Signals"/>.</param>
/// <param name="Sensitivity">0: speaks only when they must; 1: reacts to everything. Set by the runner from the personality.</param>
public sealed record FloorCandidate(int Player, IReadOnlyList<double> Values, double Sensitivity = 0.5);

/// <summary>
/// In a game where one player speaks at a time: who may get the floor, and all that is known
/// of their situation. Secret: never shown to a player.
/// </summary>
/// <param name="Debate">What the arbiter's dashboard shows; the scores do not depend on it.</param>
/// <param name="Match">Set by the runner.</param>
public sealed record FloorRequest(
    IReadOnlyList<FloorSignal> Signals, IReadOnlyList<FloorCandidate> Candidates, FloorDebate? Debate = null, Guid Match = default);

/// <param name="Events">Everything public since the start of the match, in order: the arbiter keeps what is new to it.</param>
public sealed record FloorDebate(double Seconds, IReadOnlyList<FloorSeat> Seats, IReadOnlyList<FloorEvent> Events);

public sealed record FloorSeat(int Player, string Name, bool Alive);

/// <param name="Kind">"message", "pass", "vote" or "out" (the player left the game).</param>
/// <param name="Mentions">Who a message is about, when it was said with one speaker at a time.</param>
public sealed record FloorEvent(string Kind, double Seconds, int Actor, int? Target = null, string? Text = null,
    IReadOnlyList<PlayerMention>? Mentions = null);

/// <summary>Actions answered to a <see cref="FloorRequest"/>: they come from the arbiter, not from a player.</summary>
public static class FloorActions
{
    /// <summary>The urge to speak of each candidate, in <see cref="GameAction.Urges"/>.</summary>
    public const string Urges = "floor_urges";

    /// <summary>The arbiter did not answer: the game goes on without it for now.</summary>
    public const string Unavailable = "floor_unavailable";

    public static bool Contains(string kind) => kind is Urges or Unavailable;
}

/// <summary>Measures how much each candidate wants to speak. Its answer is recorded with the match, so replays never call it.</summary>
public interface IFloorArbiter
{
    /// <returns>One score from 0 to 1 per candidate; above 0.5, they want to speak.</returns>
    Task<IReadOnlyList<PlayerInterest>> ScoreAsync(FloorRequest request, CancellationToken cancellationToken);
}
