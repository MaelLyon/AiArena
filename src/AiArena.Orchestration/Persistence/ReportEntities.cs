namespace AiArena.Orchestration.Persistence;

/// <summary>A version of the code seen running: the commit it was deployed from.</summary>
public sealed class ArenaVersionEntity
{
    public string Id { get; set; } = "";
    public string? Subject { get; set; }
    public DateTime? CommittedAt { get; set; }
    public DateTime FirstSeenAt { get; set; }
    public DateTime LastSeenAt { get; set; }
}

/// <summary>
/// A report over a period, frozen when made: its figures do not move when definitions or data
/// change later, so that reports compare with each other.
/// </summary>
public sealed class ReportEntity
{
    public Guid Id { get; set; }
    public long Number { get; set; }

    /// <summary>"weekly", "monthly" or "manual".</summary>
    public string Kind { get; set; } = "";
    public string Title { get; set; } = "";

    /// <summary>Start, included, and end, excluded, in UTC.</summary>
    public DateTime From { get; set; }
    public DateTime To { get; set; }
    public DateTime CreatedAt { get; set; }

    /// <summary>Layout of <see cref="DataJson"/>.</summary>
    public int Format { get; set; }
    public string DataJson { get; set; } = "";

    /// <summary>Text written by the AI judge (later); null when none.</summary>
    public string? Summary { get; set; }
    public string? SummaryBy { get; set; }
}
