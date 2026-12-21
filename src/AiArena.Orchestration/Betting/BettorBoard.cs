using AiArena.Orchestration.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AiArena.Orchestration.Betting;

/// <summary>What one spectator bet on a settled bet, as the platform reports it.</summary>
/// <param name="OutcomeId">The answer chosen: a <see cref="AiArena.Core.Games.BetOutcome.Id"/>.</param>
/// <param name="PointsWon">Points paid out, stake included; 0 when lost.</param>
public sealed record BetPredictor(string UserId, string Login, string Name, string OutcomeId, long PointsUsed, long PointsWon);

/// <summary>One spectator in the leaderboard.</summary>
/// <param name="Net">Points paid out minus points bet: what the bets brought in.</param>
public sealed record BettorStats(string Login, string Name, int Bets, int Wins, long PointsUsed, long PointsWon, long Net);

/// <param name="Predictions">Settled bets with known bettors, in the period.</param>
public sealed record BettorsResponse(IReadOnlyList<BettorStats> Bettors, int Predictions, long PointsUsed);

/// <summary>A spectator's winning bet, for the stream's ticker.</summary>
public sealed record RecentWin(string Name, long MatchNumber, long PointsUsed, long PointsWon, DateTime SettledAt);

public enum BettorSort { Net, Won, Used, Bets, Wins }

/// <summary>
/// The spectators who bet: kept when a bet is settled, read for the leaderboard of the site and
/// of the stream. The platform names only the biggest bettors of each answer (ten on Twitch).
/// </summary>
public sealed class BettorBoard(IDbContextFactory<ArenaDbContext> contexts, MatchStore store)
{
    public async Task SaveAsync(string predictionId, long matchNumber, string? winner, IReadOnlyList<BetPredictor> predictors,
        DateTime settledAt, CancellationToken ct = default)
    {
        if (predictors.Count == 0)
            return;
        await store.EnsureCreatedAsync(ct);
        await using var db = await contexts.CreateDbContextAsync(ct);
        if (await db.BettorResults.AnyAsync(r => r.PredictionId == predictionId, ct))
            return;
        // One line per spectator: a spectator bets on a single answer.
        foreach (var p in predictors.DistinctBy(p => p.UserId))
            db.BettorResults.Add(new BettorResultEntity
            {
                PredictionId = Cut(predictionId),
                UserId = Cut(p.UserId),
                Login = Cut(p.Login),
                Name = Cut(p.Name.Length > 0 ? p.Name : p.Login),
                MatchNumber = matchNumber,
                OutcomeId = Cut(p.OutcomeId),
                Won = winner is not null && p.OutcomeId == winner,
                PointsUsed = Math.Max(0, p.PointsUsed),
                PointsWon = Math.Max(0, p.PointsWon),
                SettledAt = settledAt,
            });
        await db.SaveChangesAsync(ct);
    }

    public async Task<BettorsResponse> LeaderboardAsync(DateTime? since, BettorSort sort, int limit, CancellationToken ct = default)
    {
        await store.EnsureCreatedAsync(ct);
        await using var db = await contexts.CreateDbContextAsync(ct);
        var results = db.BettorResults.AsNoTracking();
        if (since is { } from)
            results = results.Where(r => r.SettledAt >= from);

        var rows = await results.GroupBy(r => r.UserId).Select(g => new
        {
            UserId = g.Key,
            Bets = g.Count(),
            Wins = g.Count(r => r.Won),
            Used = g.Sum(r => r.PointsUsed),
            Won = g.Sum(r => r.PointsWon),
            Last = g.Max(r => r.SettledAt),
        }).ToListAsync(ct);
        var predictions = await results.Select(r => r.PredictionId).Distinct().CountAsync(ct);

        var ordered = sort switch
        {
            BettorSort.Won => rows.OrderByDescending(r => r.Won),
            BettorSort.Used => rows.OrderByDescending(r => r.Used),
            BettorSort.Bets => rows.OrderByDescending(r => r.Bets),
            BettorSort.Wins => rows.OrderByDescending(r => r.Wins),
            _ => rows.OrderByDescending(r => r.Won - r.Used),
        };
        var top = ordered.ThenByDescending(r => r.Won - r.Used).ThenBy(r => r.UserId, StringComparer.Ordinal).Take(limit).ToList();

        // The name each spectator had on their latest bet.
        var ids = top.Select(r => r.UserId).ToList();
        var names = (await db.BettorResults.AsNoTracking().Where(r => ids.Contains(r.UserId))
                .Select(r => new { r.UserId, r.Login, r.Name, r.SettledAt }).ToListAsync(ct))
            .GroupBy(r => r.UserId).ToDictionary(g => g.Key, g => g.MaxBy(r => r.SettledAt)!);

        var bettors = top.Select(r => new BettorStats(names[r.UserId].Login, names[r.UserId].Name, r.Bets, r.Wins, r.Used, r.Won, r.Won - r.Used))
            .ToList();
        return new BettorsResponse(bettors, predictions, rows.Sum(r => r.Used));
    }

    /// <summary>One spectator's line and rank by net gain, or null when Twitch never named them.</summary>
    public async Task<(BettorStats Stats, int Rank)?> StatsOfAsync(string userId, CancellationToken ct = default)
    {
        await store.EnsureCreatedAsync(ct);
        await using var db = await contexts.CreateDbContextAsync(ct);
        var mine = await db.BettorResults.AsNoTracking().Where(r => r.UserId == userId).OrderBy(r => r.SettledAt).ToListAsync(ct);
        if (mine.Count == 0)
            return null;
        var used = mine.Sum(r => r.PointsUsed);
        var won = mine.Sum(r => r.PointsWon);
        var net = won - used;
        var ahead = await db.BettorResults.AsNoTracking().GroupBy(r => r.UserId)
            .Select(g => g.Sum(r => r.PointsWon) - g.Sum(r => r.PointsUsed)).CountAsync(n => n > net, ct);
        var last = mine[^1];
        return (new BettorStats(last.Login, last.Name, mine.Count, mine.Count(r => r.Won), used, won, net), ahead + 1);
    }

    /// <summary>The latest winning bets, biggest first within a settled bet.</summary>
    public async Task<IReadOnlyList<RecentWin>> RecentWinsAsync(int limit, CancellationToken ct = default)
    {
        await store.EnsureCreatedAsync(ct);
        await using var db = await contexts.CreateDbContextAsync(ct);
        return await db.BettorResults.AsNoTracking().Where(r => r.Won && r.PointsWon > r.PointsUsed)
            .OrderByDescending(r => r.SettledAt).ThenByDescending(r => r.PointsWon).Take(limit)
            .Select(r => new RecentWin(r.Name, r.MatchNumber, r.PointsUsed, r.PointsWon, r.SettledAt)).ToListAsync(ct);
    }

    private static string Cut(string text) => text.Length <= 64 ? text : text[..64];
}
