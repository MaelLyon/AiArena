namespace AiArena.Orchestration.Persistence;

public enum ScenarioStatus
{
    /// <summary>Waiting for the administrator: its expected answer is not checked yet.</summary>
    Draft,

    /// <summary>In the battery: every run asks it.</summary>
    Validated,

    /// <summary>Kept for the record, never asked.</summary>
    Discarded,
}

/// <summary>A frozen decision of a real match, put to models again (Core.Evals).</summary>
public sealed class ScenarioEntity
{
    public Guid Id { get; set; }

    /// <summary>Order of creation, 1-based, to name it.</summary>
    public long Number { get; set; }

    public string GameType { get; set; } = "";
    public string Title { get; set; } = "";
    public ScenarioStatus Status { get; set; }

    /// <summary>ScenarioExpectation as JSON; null until someone writes it.</summary>
    public string? ExpectationJson { get; set; }

    /// <summary>Who wrote the expected answer: "rules" (the game's suggestion), "admin", later "judge".</summary>
    public string? ExpectedBy { get; set; }

    /// <summary>The DecisionContext the player was given, as JSON: the scenario itself.</summary>
    public string ContextJson { get; set; } = "";

    /// <summary>The player's language and memory, given to every model asked.</summary>
    public string Language { get; set; } = "";
    public string Memory { get; set; } = "";

    /// <summary>Where it comes from: the match, the decision, who played it, the indicator that found it.</summary>
    public Guid? SourceMatchId { get; set; }
    public long? SourceMatchNumber { get; set; }
    public int? SourceAction { get; set; }
    public string? SourceModel { get; set; }
    public string? SourceIndicator { get; set; }

    /// <summary>The move actually played in the match, as JSON (GameAction).</summary>
    public string? SourceActionJson { get; set; }

    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public enum EvalRunStatus
{
    Running,
    Completed,

    /// <summary>Stopped by its cost ceiling or the budget: the trials played are kept.</summary>
    Stopped,

    /// <summary>Stopped by an error or a restart: the trials played are kept.</summary>
    Failed,
}

/// <summary>One run of the battery: every validated scenario, asked to every model, k times.</summary>
public sealed class EvalRunEntity
{
    public Guid Id { get; set; }
    public long Number { get; set; }
    public EvalRunStatus Status { get; set; }

    /// <summary>"manual" or "weekly".</summary>
    public string Trigger { get; set; } = "";

    /// <summary>Models asked, as a JSON array.</summary>
    public string ModelsJson { get; set; } = "[]";
    public int Trials { get; set; }
    public int Scenarios { get; set; }
    public int TrialsPlanned { get; set; }
    public int TrialsDone { get; set; }
    public decimal MaxCostUsd { get; set; }

    /// <summary>Known cost so far: counted in the arena's monthly and daily budget.</summary>
    public decimal CostUsd { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }
    public string? Error { get; set; }

    /// <summary>The code that ran it (<see cref="ArenaVersion.Id"/>).</summary>
    public string? Version { get; set; }
}

/// <summary>One answer of one model to one scenario, graded by code.</summary>
public sealed class EvalTrialEntity
{
    public Guid RunId { get; set; }
    public int Index { get; set; }
    public Guid ScenarioId { get; set; }
    public string Model { get; set; } = "";

    /// <summary>1 to k.</summary>
    public int Trial { get; set; }
    public bool Passed { get; set; }
    public string Reason { get; set; } = "";

    /// <summary>The expectation it was graded against, as JSON: a scenario may change afterwards.</summary>
    public string ExpectationJson { get; set; } = "";

    /// <summary>The valid move (GameAction as JSON), null when every attempt failed.</summary>
    public string? ActionJson { get; set; }
    public string? Thought { get; set; }
    public string ErrorsJson { get; set; } = "[]";
    public int Attempts { get; set; }
    public decimal CostUsd { get; set; }
    public long InputTokens { get; set; }
    public long OutputTokens { get; set; }
    public double DurationMs { get; set; }
    public DateTime At { get; set; }
}
