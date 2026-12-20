namespace AiArena.Core.Games;

/// <summary>One answer spectators can bet on.</summary>
/// <param name="Id">Stable id the game gives back as the winner, never shown.</param>
/// <param name="Label">Shown to spectators, at most <see cref="BetProposal.MaxLabelLength"/> characters.</param>
public sealed record BetOutcome(string Id, string Label);

/// <summary>
/// What spectators bet on in one match: a question and its possible answers. The game only
/// states the terms and, at the end, the winning answer; the site runs the bet.
/// </summary>
public sealed record BetProposal(string Title, IReadOnlyList<BetOutcome> Outcomes)
{
    // Limits of the strictest platform the site supports (Twitch predictions).
    public const int MaxTitleLength = 45;
    public const int MaxLabelLength = 25;
    public const int MinOutcomes = 2;
    public const int MaxOutcomes = 10;
}
