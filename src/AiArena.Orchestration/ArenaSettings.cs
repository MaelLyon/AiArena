using AiArena.Core.Agents.Llm;

namespace AiArena.Orchestration;

/// <summary>Where deploy/veilleur runs. Without a URL, debates never use it.</summary>
public sealed class VeilleurSettings
{
    public string? Url { get; set; }

    /// <summary>Required by the service when it listens beyond its own machine. Set it from the environment (Arena__Veilleur__Token).</summary>
    public string? Token { get; set; }

    public double TimeoutSeconds { get; set; } = 3;

    /// <summary>Name of this arena on the service's dashboard.</summary>
    public string Source { get; set; } = "arena";
}

/// <summary>
/// Configuration of the arena, bound from the "Arena" section. Lists are empty by default and
/// replaced by their documented defaults when left empty: the configuration binder appends
/// to pre-filled lists instead of replacing them.
/// </summary>
public sealed class ArenaSettings
{
    public const string Section = "Arena";

    public string GameType { get; set; } = "werewolf";
    public int MinPlayers { get; set; } = 6;
    public int MaxPlayers { get; set; } = 8;

    /// <summary>Models that may take a seat: "random" or provider:model[@effort].</summary>
    public List<RosterEntry> Roster { get; set; } = [];

    /// <summary>Personalities drawn for casual matches. Default: the whole catalog.</summary>
    public List<string> Personalities { get; set; } = [];

    /// <summary>Memory modes drawn for casual matches ("full", "none", "window:N"). Default: full.</summary>
    public List<string> MemoryModes { get; set; } = [];

    /// <summary>Languages; one is drawn per match, all players use it. Default: fr.</summary>
    public List<string> Languages { get; set; } = [];

    /// <summary>
    /// Share of ranked matches, 0 to 1. Ranked matches use standard conditions (neutral
    /// personality, full memory) so that their results can be compared; casual ones vary.
    /// </summary>
    public double RankedShare { get; set; } = 0.5;

    /// <summary>Options passed to the game engine, e.g. discussionSeconds.</summary>
    public Dictionary<string, string> GameOptions { get; set; } = [];

    /// <summary>Service that says who wants to speak in a debate (game option "veilleur").</summary>
    public VeilleurSettings Veilleur { get; set; } = new();

    /// <summary>Matches planned ahead, so the next ones can be announced.</summary>
    public int QueueSize { get; set; } = 3;

    public TimeSpan DelayBetweenMatches { get; set; } = TimeSpan.Zero;

    /// <summary>
    /// Hides matches with a simulated seat ("random") from spectators: lists, replays, reruns
    /// and the leaderboard. They stay in the database.
    /// </summary>
    public bool HideSimulatedMatches { get; set; }

    /// <summary>
    /// "continuous" (default): matches follow one another, planned QueueSize ahead.
    /// "on-demand": an administrator adds a match to the queue (POST /api/admin/matches) and
    /// only queued matches are played, so no model is paid for unless someone decides to.
    /// </summary>
    public string StartMode { get; set; } = "continuous";

    public bool IsOnDemand => StartMode.Equals("on-demand", StringComparison.OrdinalIgnoreCase);

    /// <summary>Matches queued at most, in on-demand mode: further requests are refused.</summary>
    public int MaxPendingRequests { get; set; } = 3;

    /// <summary>
    /// Secret that the admin endpoints expect in the X-Admin-Token header. Unset: the admin
    /// endpoints do not exist. Set it from the environment (Arena__AdminToken), never in a file.
    /// </summary>
    public string? AdminToken { get; set; }

    /// <summary>
    /// When set, no new match is played while this many completed matches still wait to be
    /// broadcast: generation stays just ahead of the channel instead of spending in advance.
    /// </summary>
    public int? MaxBufferedMatches { get; set; }

    /// <summary>Wait before checking again when the budget is spent.</summary>
    public TimeSpan IdlePollInterval { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>An interrupted match is resumed this many times at most, then marked failed.</summary>
    public int MaxResumes { get; set; } = 2;

    /// <summary>Seed of the schedule. Random when not set; each match stores its own seed anyway.</summary>
    public ulong? Seed { get; set; }

    /// <summary>Stops the application after this many finished matches (completed, aborted or failed). Unset: run forever.</summary>
    public int? StopAfterMatches { get; set; }

    public int DecisionTimeoutSeconds { get; set; } = 120;
    public int MaxAttempts { get; set; } = 3;

    public BudgetSettings Budget { get; set; } = new();

    public IReadOnlyList<string> EffectivePersonalities => Personalities.Count > 0 ? Personalities : [.. Core.Agents.Llm.Personalities.Known];
    public IReadOnlyList<string> EffectiveMemoryModes => MemoryModes.Count > 0 ? MemoryModes : ["full"];
    // Empty entries come from unset environment variables (Arena__Languages__1=).
    public IReadOnlyList<string> EffectiveLanguages =>
        Languages.Where(l => !string.IsNullOrWhiteSpace(l)).Select(l => l.Trim().ToLowerInvariant()).ToList() is { Count: > 0 } set ? set : ["fr"];

    public void Validate()
    {
        if (Roster.Count(r => r.Enabled && r.Weight > 0) == 0)
            throw new InvalidOperationException("Arena:Roster has no enabled model.");
        if (MinPlayers > MaxPlayers)
            throw new InvalidOperationException("Arena:MinPlayers is greater than Arena:MaxPlayers.");
        if (RankedShare is < 0 or > 1)
            throw new InvalidOperationException("Arena:RankedShare must be between 0 and 1.");
        if (!IsOnDemand && !StartMode.Equals("continuous", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Arena:StartMode '{StartMode}' is unknown: use continuous or on-demand.");
        if (MaxPendingRequests < 1)
            throw new InvalidOperationException("Arena:MaxPendingRequests must be at least 1.");
        if (QueueSize < 1)
            throw new InvalidOperationException("Arena:QueueSize must be at least 1.");
        foreach (var memory in EffectiveMemoryModes)
            MemoryPolicy.Parse(memory);
        Budget.Validate();
    }
}

/// <param name="Model">"random" or provider:model[@effort].</param>
/// <param name="Weight">Relative chance of getting each seat.</param>
public sealed class RosterEntry
{
    public string Model { get; set; } = "random";
    public double Weight { get; set; } = 1;
    public bool Enabled { get; set; } = true;

    public bool IsSimulated => Model.Equals("random", StringComparison.OrdinalIgnoreCase);

    /// <summary>The model id without provider prefix nor effort suffix, as priced in the catalog.</summary>
    public static string ModelId(string spec)
    {
        var id = spec[(spec.IndexOf(':') + 1)..];
        var at = id.LastIndexOf('@');
        return at > 0 ? id[..at] : id;
    }
}

/// <summary>
/// Spending limits in USD. Months and days are calendar periods in UTC. These limits are a
/// second line of defense: also set spending limits in each provider's console.
/// </summary>
public sealed class BudgetSettings
{
    public decimal MonthlyUsd { get; set; } = 30m;
    public decimal? DailyUsd { get; set; }

    /// <summary>
    /// Cost ceiling of one match. A new match only starts when at least this much budget is
    /// left, so the limits are never exceeded by more than one batch of decisions.
    /// </summary>
    public decimal MaxPerMatchUsd { get; set; } = 0.50m;

    /// <summary>Shares of a limit at which a warning is logged.</summary>
    public List<double> AlertThresholds { get; set; } = [];

    /// <summary>
    /// Models with no known price cannot be capped. They are refused unless this is set, and
    /// their cost then counts as zero.
    /// </summary>
    public bool AllowUnpricedModels { get; set; }

    public IReadOnlyList<double> EffectiveAlertThresholds => AlertThresholds.Count > 0 ? AlertThresholds : [0.5, 0.8, 1.0];

    public void Validate()
    {
        if (MonthlyUsd < 0 || DailyUsd < 0 || MaxPerMatchUsd <= 0)
            throw new InvalidOperationException("Arena:Budget limits must be positive.");
    }
}
