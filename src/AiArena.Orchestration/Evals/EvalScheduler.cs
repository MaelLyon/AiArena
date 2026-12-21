using AiArena.Orchestration.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AiArena.Orchestration.Evals;

/// <summary>
/// Runs the battery once a week when the settings ask for it. A slot missed while the arena was
/// down is still run within the day that follows; a slot already run (by any trigger) is not repeated.
/// </summary>
public sealed class EvalScheduler(
    EvalService evals,
    IDbContextFactory<ArenaDbContext> contexts,
    TimeProvider time,
    ILogger<EvalScheduler> logger) : BackgroundService
{
    public static readonly TimeSpan Period = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan Window = TimeSpan.FromHours(24);

    /// <summary>The last slot at or before <paramref name="now"/>.</summary>
    public static DateTime LastSlot(DateTime now, DayOfWeek day, int hourUtc)
    {
        var slot = now.Date.AddHours(hourUtc).AddDays(-(((int)now.DayOfWeek - (int)day + 7) % 7));
        return slot > now ? slot.AddDays(-7) : slot;
    }

    /// <summary>Starts the weekly run if it is due. Returns whether one was started.</summary>
    public async Task<bool> TickAsync(CancellationToken ct)
    {
        var settings = await evals.GetSettingsAsync(ct);
        if (!settings.Weekly || evals.RunningId is not null)
            return false;
        var now = time.GetUtcNow().UtcDateTime;
        var slot = LastSlot(now, settings.Day, settings.HourUtc);
        if (now - slot > Window)
            return false;
        await using (var db = await contexts.CreateDbContextAsync(ct))
        {
            if (await db.EvalRuns.AnyAsync(r => r.Trigger == "weekly" && r.StartedAt >= slot, ct))
                return false;
        }
        var (run, error) = await evals.StartAsync(new EvalStartRequest(), "weekly", ct);
        if (run is null)
            logger.LogWarning("Weekly evaluation not started: {Error}", error);
        return run is not null;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await evals.CloseInterruptedAsync(stoppingToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Could not close interrupted evaluation runs.");
        }
        using var timer = new PeriodicTimer(Period, time);
        do
        {
            try
            {
                await TickAsync(stoppingToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogError(e, "Weekly evaluation check failed.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
