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

/// <summary>
/// A short bet a game proposes while a match airs ("who will the village vote out?"), on
/// something the events already played settle further on. The site opens it while the
/// answer is still to come on screen and settles it when <see cref="ResolvesAt"/> airs.
/// </summary>
/// <param name="ResolvesAt">Index, in the events given, of the event that settles it.</param>
/// <param name="Winner">The winning <see cref="BetOutcome.Id"/>; null refunds the bets.</param>
public sealed record SideBet(BetProposal Proposal, int ResolvesAt, string? Winner);

/// <summary>A moment of a match worth a clip.</summary>
/// <param name="Title">Short, in the spectators' language.</param>
/// <param name="Always">Clipped even past the per-match limit and spacing: the end of the match.</param>
public sealed record Highlight(string Title, bool Always = false);
