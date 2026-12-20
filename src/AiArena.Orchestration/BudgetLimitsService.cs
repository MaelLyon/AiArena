using System.Text.Json;
using AiArena.Orchestration.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AiArena.Orchestration;

/// <summary>The spending caps an administrator can change, in USD. DailyUsd null: no daily cap.</summary>
public sealed record BudgetLimits(decimal MonthlyUsd, decimal? DailyUsd, decimal MaxPerMatchUsd);

/// <summary>
/// The monthly, daily and per-match caps. They start from the configuration; once an
/// administrator saves them they are kept in the database and win over the configuration,
/// across restarts. A match already planned or playing keeps the ceiling it was given.
/// </summary>
public sealed class BudgetLimitsService(ArenaSettings settings, IDbContextFactory<ArenaDbContext> contexts, MatchStore store)
{
    public const string SettingKey = "budget";
    public const decimal MaxMonthlyUsd = 10_000m;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim _gate = new(1, 1);

    public BudgetLimits Current => new(settings.Budget.MonthlyUsd, settings.Budget.DailyUsd, settings.Budget.MaxPerMatchUsd);

    /// <summary>Applies the caps saved in the database, if any. Saved caps no longer valid are ignored.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        await store.EnsureCreatedAsync(ct);
        await using var db = await contexts.CreateDbContextAsync(ct);
        var saved = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == SettingKey, ct);
        if (saved is not null && JsonSerializer.Deserialize<BudgetLimits>(saved.Value, Json) is { } limits && Validate(limits) is null)
            Apply(limits);
    }

    /// <summary>Checks, saves and applies the caps. Returns why they were refused, or null.</summary>
    public async Task<string?> SaveAsync(BudgetLimits limits, DateTime now, CancellationToken ct = default)
    {
        if (Validate(limits) is { } error)
            return error;
        await _gate.WaitAsync(ct);
        try
        {
            await store.EnsureCreatedAsync(ct);
            await using var db = await contexts.CreateDbContextAsync(ct);
            var saved = await db.Settings.FirstOrDefaultAsync(s => s.Key == SettingKey, ct);
            if (saved is null)
                db.Settings.Add(saved = new SettingEntity { Key = SettingKey });
            saved.Value = JsonSerializer.Serialize(limits, Json);
            saved.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            Apply(limits);
            return null;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Why caps cannot be used, or null when they can.</summary>
    public static string? Validate(BudgetLimits limits)
    {
        if (limits.MonthlyUsd is < 0 or > MaxMonthlyUsd)
            return $"Budget du mois : entre 0 et {MaxMonthlyUsd} $.";
        if (limits.DailyUsd is { } day && (day < 0 || day > limits.MonthlyUsd))
            return "Budget du jour : entre 0 et le budget du mois.";
        if (limits.MaxPerMatchUsd is <= 0 or > ArenaOrchestrator.MaxCeilingUsd)
            return $"Plafond par partie : plus de 0 et au plus {ArenaOrchestrator.MaxCeilingUsd} $.";
        return null;
    }

    private void Apply(BudgetLimits limits)
    {
        settings.Budget.MonthlyUsd = limits.MonthlyUsd;
        settings.Budget.DailyUsd = limits.DailyUsd;
        settings.Budget.MaxPerMatchUsd = limits.MaxPerMatchUsd;
    }
}
