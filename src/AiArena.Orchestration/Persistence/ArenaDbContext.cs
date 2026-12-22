using Microsoft.EntityFrameworkCore;

namespace AiArena.Orchestration.Persistence;

public enum MatchStatus
{
    /// <summary>Planned, waiting for its turn.</summary>
    Scheduled,

    /// <summary>Being played, or interrupted by a crash and waiting to be resumed.</summary>
    Running,

    Completed,

    /// <summary>Stopped by its cost ceiling.</summary>
    Aborted,

    /// <summary>Could not be played or resumed.</summary>
    Failed,
}

public sealed class MatchEntity
{
    public Guid Id { get; set; }

    /// <summary>Order of creation, 1-based.</summary>
    public long Number { get; set; }

    public string GameType { get; set; } = "";
    public MatchStatus Status { get; set; }
    public bool Ranked { get; set; }

    /// <summary>Cost ceiling set for this match by the administrator; null: Arena:Budget:MaxPerMatchUsd.</summary>
    public decimal? MaxCostUsd { get; set; }

    /// <summary>GameConfiguration as JSON: everything the engine needs to replay the match.</summary>
    public string ConfigurationJson { get; set; } = "";

    public DateTime CreatedAt { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? EndedAt { get; set; }

    public string? Outcome { get; set; }
    public string? Reason { get; set; }
    public string? Error { get; set; }
    public int Resumes { get; set; }
    public bool ReplayVerified { get; set; }

    /// <summary>Known cost so far; unpriced calls are counted in <see cref="UnpricedCalls"/>.</summary>
    public decimal CostUsd { get; set; }
    public int Calls { get; set; }
    public int UnpricedCalls { get; set; }
    public long InputTokens { get; set; }
    public long OutputTokens { get; set; }
    public long CacheReadTokens { get; set; }
    public long CacheWriteTokens { get; set; }

    /// <summary>Times the match was shown on the channel, and when last.</summary>
    public int BroadcastCount { get; set; }
    public DateTime? LastBroadcastAt { get; set; }

    public int ActionCount { get; set; }
    public int EventCount { get; set; }

    /// <summary>The code that played it (<see cref="ArenaVersion.Id"/>), from its start; null before versions were kept.</summary>
    public string? Version { get; set; }

    public List<SeatEntity> Seats { get; set; } = [];
}

public sealed class SeatEntity
{
    public Guid MatchId { get; set; }
    public int Seat { get; set; }

    /// <summary>"random" or provider:model[@effort], as planned.</summary>
    public string Model { get; set; } = "";
    public string Personality { get; set; } = "";
    public string Memory { get; set; } = "";
    public string Language { get; set; } = "";

    /// <summary>AgentDescriptor as JSON, filled when the match starts.</summary>
    public string? AgentJson { get; set; }

    /// <summary>Filled when the match ends.</summary>
    public string? Role { get; set; }
    public string? Team { get; set; }
    public bool? Won { get; set; }

    public decimal CostUsd { get; set; }
    public int Calls { get; set; }
    public int Fallbacks { get; set; }

    /// <summary>
    /// Behaviour indicators of this seat as JSON, key -> { value, opportunities }, computed by
    /// code when the match ends (BehaviorMetrics). Null until computed.
    /// </summary>
    public string? BehaviorJson { get; set; }

    /// <summary>Version of the definitions <see cref="BehaviorJson"/> was computed with (BehaviorMetrics.VersionOf); 0 before versions.</summary>
    public int BehaviorVersion { get; set; }
}

public sealed class ActionEntity
{
    public Guid MatchId { get; set; }
    public int Index { get; set; }
    public int Actor { get; set; }
    public string Kind { get; set; } = "";
    public bool IsFallback { get; set; }

    /// <summary>The whole RecordedAction as JSON: action, attempts, errors, thought, usage.</summary>
    public string Json { get; set; } = "";
}

public sealed class EventEntity
{
    public Guid MatchId { get; set; }
    public int Sequence { get; set; }
    public int Round { get; set; }
    public string Type { get; set; } = "";
    public long TimeMs { get; set; }

    /// <summary>The whole GameEvent as JSON, visibility and audience included.</summary>
    public string Json { get; set; } = "";
}

/// <summary>A setting changed from the administration, kept across restarts; the value is JSON.</summary>
public sealed class SettingEntity
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
    public DateTime UpdatedAt { get; set; }
}

/// <summary>
/// What one spectator bet on one settled prediction, as the platform reports it: Twitch only
/// names the ten who bet the most on each answer, so small bets are missing.
/// </summary>
public sealed class BettorResultEntity
{
    /// <summary>The platform's id of the prediction.</summary>
    public string PredictionId { get; set; } = "";

    /// <summary>The platform's id of the spectator: stable when they rename.</summary>
    public string UserId { get; set; } = "";

    public string Login { get; set; } = "";
    public string Name { get; set; } = "";
    public long MatchNumber { get; set; }

    /// <summary>The answer chosen: a BetOutcome id of the game.</summary>
    public string OutcomeId { get; set; } = "";

    public bool Won { get; set; }
    public long PointsUsed { get; set; }

    /// <summary>Points paid out to the spectator, stake included; 0 when lost.</summary>
    public long PointsWon { get; set; }

    public DateTime SettledAt { get; set; }
}

/// <summary>
/// The moments of a match a model picked for clips and shorts, as JSON (CuratedMoment list),
/// with what the call cost. Empty with an error when the call failed: rules pick instead.
/// </summary>
public sealed class MatchCurationEntity
{
    public Guid MatchId { get; set; }
    public string Model { get; set; } = "";
    public string Json { get; set; } = "[]";
    public string? Error { get; set; }
    public decimal CostUsd { get; set; }
    public DateTime CreatedAt { get; set; }
}

/// <summary>A clip the site made of the stream at a highlight of a match.</summary>
public sealed class ClipEntity
{
    /// <summary>The platform's id: https://clips.twitch.tv/{Id}.</summary>
    public string Id { get; set; } = "";

    public Guid MatchId { get; set; }
    public long MatchNumber { get; set; }
    public string Title { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// Matches, seats, every recorded action and every event. JSON columns are plain text, so
/// the same model runs on SQLite (local) and PostgreSQL.
/// </summary>
public sealed class ArenaDbContext(DbContextOptions<ArenaDbContext> options) : DbContext(options)
{
    public DbSet<MatchEntity> Matches => Set<MatchEntity>();
    public DbSet<SeatEntity> Seats => Set<SeatEntity>();
    public DbSet<ActionEntity> Actions => Set<ActionEntity>();
    public DbSet<EventEntity> Events => Set<EventEntity>();
    public DbSet<SettingEntity> Settings => Set<SettingEntity>();
    public DbSet<ScenarioEntity> Scenarios => Set<ScenarioEntity>();
    public DbSet<EvalRunEntity> EvalRuns => Set<EvalRunEntity>();
    public DbSet<EvalTrialEntity> EvalTrials => Set<EvalTrialEntity>();
    public DbSet<ArenaVersionEntity> Versions => Set<ArenaVersionEntity>();
    public DbSet<ReportEntity> Reports => Set<ReportEntity>();
    public DbSet<AlertEntity> Alerts => Set<AlertEntity>();
    public DbSet<BettorResultEntity> BettorResults => Set<BettorResultEntity>();
    public DbSet<ClipEntity> Clips => Set<ClipEntity>();
    public DbSet<MatchCurationEntity> Curations => Set<MatchCurationEntity>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<SettingEntity>(setting =>
        {
            setting.HasKey(s => s.Key);
            setting.Property(s => s.Key).HasMaxLength(64);
        });

        model.Entity<BettorResultEntity>(result =>
        {
            result.HasKey(r => new { r.PredictionId, r.UserId });
            result.HasIndex(r => r.UserId);
            result.HasIndex(r => r.SettledAt);
            result.Property(r => r.PredictionId).HasMaxLength(64);
            result.Property(r => r.UserId).HasMaxLength(64);
            result.Property(r => r.Login).HasMaxLength(64);
            result.Property(r => r.Name).HasMaxLength(64);
            result.Property(r => r.OutcomeId).HasMaxLength(64);
        });

        model.Entity<MatchCurationEntity>(curation =>
        {
            curation.HasKey(c => c.MatchId);
            curation.HasIndex(c => c.CreatedAt);
            curation.Property(c => c.Model).HasMaxLength(128);
            curation.Property(c => c.CostUsd).HasPrecision(18, 8);
        });

        model.Entity<ClipEntity>(clip =>
        {
            clip.HasKey(c => c.Id);
            clip.HasIndex(c => c.CreatedAt);
            clip.Property(c => c.Id).HasMaxLength(128);
            clip.Property(c => c.Title).HasMaxLength(100);
        });

        model.Entity<MatchEntity>(match =>
        {
            match.HasKey(m => m.Id);
            match.HasIndex(m => m.Number).IsUnique();
            match.HasIndex(m => new { m.Status, m.Number });
            match.HasIndex(m => m.StartedAt);
            match.HasIndex(m => m.EndedAt);
            match.Property(m => m.Version).HasMaxLength(40);
            match.Property(m => m.Status).HasConversion<string>().HasMaxLength(16);
            match.Property(m => m.GameType).HasMaxLength(32);
            match.Property(m => m.Outcome).HasMaxLength(64);
            match.Property(m => m.CostUsd).HasPrecision(18, 8);
            match.Property(m => m.MaxCostUsd).HasPrecision(18, 8);
            match.HasMany(m => m.Seats).WithOne().HasForeignKey(s => s.MatchId).OnDelete(DeleteBehavior.Cascade);
        });

        model.Entity<SeatEntity>(seat =>
        {
            seat.HasKey(s => new { s.MatchId, s.Seat });
            seat.HasIndex(s => s.Model);
            seat.Property(s => s.Model).HasMaxLength(128);
            seat.Property(s => s.CostUsd).HasPrecision(18, 8);
        });

        model.Entity<ActionEntity>(action =>
        {
            action.HasKey(a => new { a.MatchId, a.Index });
            action.HasOne<MatchEntity>().WithMany().HasForeignKey(a => a.MatchId).OnDelete(DeleteBehavior.Cascade);
            action.Property(a => a.Kind).HasMaxLength(32);
        });

        model.Entity<ScenarioEntity>(scenario =>
        {
            scenario.HasKey(s => s.Id);
            scenario.HasIndex(s => s.Number).IsUnique();
            scenario.HasIndex(s => new { s.SourceMatchId, s.SourceAction });
            scenario.Property(s => s.Status).HasConversion<string>().HasMaxLength(16);
            scenario.Property(s => s.GameType).HasMaxLength(32);
            scenario.Property(s => s.Title).HasMaxLength(200);
            scenario.Property(s => s.ExpectedBy).HasMaxLength(16);
            scenario.Property(s => s.Language).HasMaxLength(16);
            scenario.Property(s => s.Memory).HasMaxLength(32);
            scenario.Property(s => s.SourceModel).HasMaxLength(128);
            scenario.Property(s => s.SourceIndicator).HasMaxLength(64);
            scenario.Property(s => s.Notes).HasMaxLength(2000);
        });

        model.Entity<EvalRunEntity>(run =>
        {
            run.HasKey(r => r.Id);
            run.HasIndex(r => r.Number).IsUnique();
            run.HasIndex(r => r.StartedAt);
            run.Property(r => r.Status).HasConversion<string>().HasMaxLength(16);
            run.Property(r => r.Trigger).HasMaxLength(16);
            run.Property(r => r.Version).HasMaxLength(40);
            run.Property(r => r.CostUsd).HasPrecision(18, 8);
            run.Property(r => r.MaxCostUsd).HasPrecision(18, 8);
        });

        model.Entity<EvalTrialEntity>(trial =>
        {
            trial.HasKey(t => new { t.RunId, t.Index });
            trial.HasOne<EvalRunEntity>().WithMany().HasForeignKey(t => t.RunId).OnDelete(DeleteBehavior.Cascade);
            trial.HasIndex(t => t.ScenarioId);
            trial.Property(t => t.Model).HasMaxLength(128);
            trial.Property(t => t.Reason).HasMaxLength(500);
            trial.Property(t => t.CostUsd).HasPrecision(18, 8);
        });

        model.Entity<ArenaVersionEntity>(version =>
        {
            version.HasKey(v => v.Id);
            version.Property(v => v.Id).HasMaxLength(40);
            version.Property(v => v.Subject).HasMaxLength(300);
        });

        model.Entity<ReportEntity>(report =>
        {
            report.HasKey(r => r.Id);
            report.HasIndex(r => r.Number).IsUnique();
            report.HasIndex(r => new { r.Kind, r.To });
            report.Property(r => r.Kind).HasMaxLength(16);
            report.Property(r => r.Title).HasMaxLength(200);
            report.Property(r => r.SummaryBy).HasMaxLength(128);
        });

        model.Entity<AlertEntity>(alert =>
        {
            alert.HasKey(a => a.Id);
            alert.HasIndex(a => a.Key);
            alert.HasIndex(a => a.LastSeenAt);
            alert.Property(a => a.Key).HasMaxLength(200);
            alert.Property(a => a.Rule).HasMaxLength(32);
            alert.Property(a => a.Model).HasMaxLength(128);
            alert.Property(a => a.Severity).HasConversion<string>().HasMaxLength(16);
            alert.Property(a => a.Title).HasMaxLength(300);
            alert.Property(a => a.Detail).HasMaxLength(2000);
            alert.Property(a => a.Link).HasMaxLength(300);
        });

        model.Entity<EventEntity>(e =>
        {
            e.HasKey(x => new { x.MatchId, x.Sequence });
            e.HasOne<MatchEntity>().WithMany().HasForeignKey(x => x.MatchId).OnDelete(DeleteBehavior.Cascade);
            e.Property(x => x.Type).HasMaxLength(48);
        });
    }
}
