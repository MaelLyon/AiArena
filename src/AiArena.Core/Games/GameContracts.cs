namespace AiArena.Core.Games;

/// <summary>
/// Exact setup of one game. Stored with every match so results can be compared and replayed.
/// Options hold game-specific rule variants as strings (e.g. "werewolves" = "2").
/// </summary>
public sealed record GameConfiguration(
    string GameType,
    int PlayerCount,
    ulong Seed,
    IReadOnlyDictionary<string, string>? Options = null)
{
    public string? GetOption(string key) =>
        Options is not null && Options.TryGetValue(key, out var value) ? value : null;
}

/// <summary>
/// A move submitted by a player. Generic on purpose: every game expresses its moves with a
/// kind, an optional target seat, optional free text and an optional number (a wait in
/// seconds, a bid quantity...), which keeps storage, replay and LLM response parsing
/// identical across games.
/// </summary>
/// <param name="Involvement">How much the player wants to take part right now, 0 to 1, when the game asks for it.</param>
/// <param name="Interest">Which other players this one wants to hear from, when the game asks for it.</param>
/// <param name="Mentions">The players the text is about, when the game asks for it.</param>
/// <param name="Urges">Answer to a <see cref="FloorRequest"/>: how much each candidate wants to speak.</param>
public sealed record GameAction(int Actor, string Kind, int? Target = null, string? Text = null, int? Amount = null, double? Involvement = null,
    IReadOnlyList<PlayerInterest>? Interest = null, IReadOnlyList<PlayerMention>? Mentions = null, IReadOnlyList<PlayerInterest>? Urges = null);

/// <summary>A player a message is about, named or not, and how: the tones belong to the game.</summary>
public sealed record PlayerMention(int Player, string Tone);

/// <summary>A score from 0 to 1 about a player, e.g. how much another one wants to hear from them.</summary>
public sealed record PlayerInterest(int Player, double Score);

/// <summary>Inclusive range allowed for <see cref="GameAction.Amount"/>.</summary>
public sealed record IntRange(int Min, int Max)
{
    public bool Contains(int value) => value >= Min && value <= Max;
}

public enum TextRequirement
{
    None,
    Optional,
    Required,
}

/// <summary>One move a player may choose for a decision, e.g. "speak", "ready" or "vote".</summary>
public sealed record ActionOption(
    string Kind,
    IReadOnlyList<int> ValidTargets,
    TextRequirement Text = TextRequirement.None,
    IntRange? Amount = null)
{
    public bool RequiresTarget => ValidTargets.Count > 0;
}

/// <summary>
/// Simulated clock of a timed phase, in virtual milliseconds. Virtual time only advances
/// through the game's own rules (typing time of a message, chosen waits), never through the
/// real latency of a model: fast and slow models have the same chances.
/// </summary>
public sealed record PhaseClock(long ElapsedMs, long DurationMs)
{
    public long RemainingMs => Math.Max(0, DurationMs - ElapsedMs);
}

/// <summary>What the engine waits for from one player: the decision and the moves allowed.</summary>
/// <param name="Floor">Set when the answer comes from an <see cref="IFloorArbiter"/> and not from the player.</param>
public sealed record DecisionRequest(
    int Player,
    string Kind,
    IReadOnlyList<ActionOption> Options,
    PhaseClock? Clock = null,
    FloorRequest? Floor = null)
{
    public ActionOption? OptionFor(string actionKind) => Options.FirstOrDefault(o => o.Kind == actionKind);

    /// <summary>Checks that an action is one of the allowed moves, with a valid target and text.</summary>
    public ValidationResult Check(GameAction action)
    {
        if (action.Actor != Player)
            return ValidationResult.Fail($"This decision belongs to player {Player}.");

        var option = OptionFor(action.Kind);
        if (option is null)
            return ValidationResult.Fail($"Action must be one of: {string.Join(", ", Options.Select(o => o.Kind))}.");
        if (option.RequiresTarget && (action.Target is not { } target || !option.ValidTargets.Contains(target)))
            return ValidationResult.Fail($"Target of '{option.Kind}' must be one of: {string.Join(", ", option.ValidTargets)}.");
        if (option.Text == TextRequirement.Required && string.IsNullOrWhiteSpace(action.Text))
            return ValidationResult.Fail($"'{option.Kind}' requires a non-empty text.");
        if (action.Amount is { } amount && option.Amount is { } range && !range.Contains(amount))
            return ValidationResult.Fail($"Amount of '{option.Kind}' must be between {range.Min} and {range.Max}.");
        return ValidationResult.Ok;
    }
}

public enum EventVisibility
{
    /// <summary>Every player and every spectator sees it.</summary>
    Public,

    /// <summary>Only the players in <see cref="GameEvent.Audience"/> (and omniscient spectators).</summary>
    Restricted,

    /// <summary>No player sees it; only spectators in "hidden information" mode and replays.</summary>
    Omniscient,
}

/// <summary>
/// Immutable, structured record of something that happened. The event log is the single
/// source of truth for live broadcast, replays and statistics. Texts are not localized here:
/// the presentation layer renders events in the viewer's language. <see cref="TimeMs"/> is the
/// virtual game time: a broadcast plays events at that pace, whatever the generation speed.
/// </summary>
public sealed record GameEvent(
    int Sequence,
    int Round,
    string Phase,
    string Type,
    EventVisibility Visibility,
    IReadOnlyList<int> Audience,
    int? Actor = null,
    int? Target = null,
    string? Text = null,
    IReadOnlyDictionary<string, string>? Data = null,
    long TimeMs = 0)
{
    public bool IsVisibleTo(int player) => Visibility switch
    {
        EventVisibility.Public => true,
        EventVisibility.Restricted => Audience.Contains(player),
        _ => false,
    };
}

public sealed record GameResult(string Outcome, IReadOnlyList<int> Winners, string Reason);

public sealed record ValidationResult(bool IsValid, string? Error = null)
{
    public static readonly ValidationResult Ok = new(true);
    public static ValidationResult Fail(string error) => new(false, error);
}

public sealed class InvalidGameActionException(string message) : InvalidOperationException(message);
