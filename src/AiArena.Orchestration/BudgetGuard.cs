using AiArena.Orchestration.Persistence;
using Microsoft.Extensions.Logging;

namespace AiArena.Orchestration;

public sealed record BudgetStatus(decimal MonthSpent, decimal MonthLimit, decimal DaySpent, decimal? DayLimit, decimal MaxPerMatch)
{
    public decimal Remaining => Math.Min(MonthLimit - MonthSpent, DayLimit is { } day ? day - DaySpent : decimal.MaxValue);

    /// <summary>A match may spend up to its ceiling, so it only starts when that much is left.</summary>
    public bool CanAfford(decimal amount) => Remaining >= amount;
}

/// <summary>
/// Monthly and daily spending, computed from the matches saved in the database, so it
/// survives restarts and includes the partial cost of interrupted or aborted matches.
/// </summary>
public sealed class BudgetGuard(MatchStore store, ArenaSettings settings, TimeProvider time, ILogger<BudgetGuard> logger)
{
    private readonly HashSet<string> _alerted = [];

    public async Task<BudgetStatus> GetStatusAsync(CancellationToken ct = default)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var monthStart = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        var dayStart = now.Date;
        var budget = settings.Budget;

        var status = new BudgetStatus(
            await store.SpentSinceAsync(monthStart, ct), budget.MonthlyUsd,
            await store.SpentSinceAsync(dayStart, ct), budget.DailyUsd,
            budget.MaxPerMatchUsd);

        Alert("month", $"{now:yyyy-MM}", status.MonthSpent, status.MonthLimit);
        if (status.DayLimit is { } dayLimit)
            Alert("day", $"{now:yyyy-MM-dd}", status.DaySpent, dayLimit);
        return status;
    }

    private void Alert(string period, string key, decimal spent, decimal limit)
    {
        if (limit <= 0)
            return;
        var share = (double)(spent / limit);
        foreach (var threshold in settings.Budget.EffectiveAlertThresholds.Where(t => share >= t).OrderByDescending(t => t).Take(1))
            if (_alerted.Add($"{key}:{threshold}"))
                logger.LogWarning("Budget alert: {Spent:0.00} USD spent this {Period}, {Share:P0} of the {Limit:0.00} USD limit.",
                    spent, period, share, limit);
    }
}
