namespace AiArena.Orchestration.Persistence;

public enum AlertSeverity
{
    Warning,
    Critical,
}

/// <summary>
/// Something the checks found wrong (Monitoring.ArenaMonitor). While it stays true it is the same
/// alert, seen again (<see cref="LastSeenAt"/>, <see cref="Seen"/>); once it stopped for a while,
/// a new finding is a new alert.
/// </summary>
public sealed class AlertEntity
{
    public Guid Id { get; set; }

    /// <summary>Rule, and model if any: what makes two findings the same alert.</summary>
    public string Key { get; set; } = "";

    public string Rule { get; set; } = "";
    public string? Model { get; set; }
    public AlertSeverity Severity { get; set; }
    public string Title { get; set; } = "";
    public string Detail { get; set; } = "";

    /// <summary>A page of the site that shows the problem (#/…).</summary>
    public string? Link { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime LastSeenAt { get; set; }

    /// <summary>Checks that found it.</summary>
    public int Seen { get; set; }

    /// <summary>When the administrator marked it as read.</summary>
    public DateTime? AcknowledgedAt { get; set; }
}
