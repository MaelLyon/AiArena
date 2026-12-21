using System.Text.Json;
using AiArena.Core.Randomness;
using AiArena.Orchestration.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AiArena.Orchestration;

public enum WishKind { Model, Personality, Option }

/// <summary>
/// What a spectator asked for the next match: a model at a seat, a personality, a game option
/// (a role). <see cref="Label"/> is what the chat reads; <see cref="RedemptionId"/> and
/// <see cref="RewardId"/> are the platform's, to pay the redemption once granted.
/// </summary>
public sealed record ViewerWish(WishKind Kind, string Value, string Label, string By, string? RedemptionId = null, string? RewardId = null);

/// <summary>Wishes a match took in, as it was planned.</summary>
public sealed record GrantedWishes(long MatchNumber, IReadOnlyList<ViewerWish> Wishes);

/// <summary>
/// Spectators' wishes for coming matches, in order, kept across restarts. The next match
/// planned takes a few of each kind (<see cref="Apply"/>); the rest wait for the following one.
/// Seats and options an administrator chose stay as chosen.
/// </summary>
public sealed class ViewerWishes(IDbContextFactory<ArenaDbContext>? contexts = null, MatchStore? store = null)
{
    public const int MaxPending = 12;
    public const int ModelsPerMatch = 3;
    public const int PersonalitiesPerMatch = 3;
    public const int OptionsPerMatch = 2;
    private const string SettingKey = "viewer-wishes";

    private readonly Lock _lock = new();
    private List<ViewerWish> _pending = [];

    /// <summary>Told once a match took wishes in: the platform pays the redemptions, the chat hears it.</summary>
    public event Func<GrantedWishes, Task>? Granted;

    public IReadOnlyList<ViewerWish> Pending
    {
        get
        {
            lock (_lock)
                return [.. _pending];
        }
    }

    public async Task LoadAsync(CancellationToken ct = default)
    {
        if (contexts is null || store is null)
            return;
        await store.EnsureCreatedAsync(ct);
        await using var db = await contexts.CreateDbContextAsync(ct);
        if (await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == SettingKey, ct) is { } saved
            && JsonSerializer.Deserialize<List<ViewerWish>>(saved.Value) is { } wishes)
            lock (_lock)
                _pending = wishes;
    }

    /// <summary>Adds a wish; why not when there is no room left.</summary>
    public async Task<string?> AddAsync(ViewerWish wish, CancellationToken ct = default)
    {
        lock (_lock)
        {
            if (_pending.Count >= MaxPending)
                return "full";
            _pending.Add(wish);
        }
        await SaveAsync(ct);
        return null;
    }

    /// <summary>
    /// The plan with the first pending wishes in it, and those wishes: models at free seats,
    /// personalities at seats (the match is then a casual one), options turned on. Pure: the
    /// wishes stay pending until <see cref="GrantAsync"/>.
    /// </summary>
    public (MatchPlan Plan, IReadOnlyList<ViewerWish> Used) Apply(MatchPlan plan, MatchSetup? setup = null)
    {
        List<ViewerWish> pending;
        lock (_lock)
            pending = [.. _pending];
        if (pending.Count == 0)
            return (plan, []);

        var random = new DeterministicRandom(DeterministicRandom.Derive(plan.Configuration.Seed, 0x57154));
        var seats = plan.Seats.ToList();
        var used = new List<ViewerWish>();
        // Seats the administrator chose keep their model.
        var free = Enumerable.Range(0, seats.Count).Where(i => setup?.Seats is not { } chosen || i >= chosen.Count || chosen[i] is null).ToList();
        random.Shuffle(free);
        foreach (var wish in pending.Where(w => w.Kind == WishKind.Model).Take(Math.Min(ModelsPerMatch, free.Count)))
        {
            var seat = free[used.Count(w => w.Kind == WishKind.Model)];
            seats[seat] = seats[seat] with { Model = wish.Value };
            used.Add(wish);
        }

        var order = Enumerable.Range(0, seats.Count).ToList();
        random.Shuffle(order);
        var personalities = pending.Where(w => w.Kind == WishKind.Personality).Take(Math.Min(PersonalitiesPerMatch, seats.Count)).ToList();
        for (var i = 0; i < personalities.Count; i++)
        {
            seats[order[i]] = seats[order[i]] with { Personality = personalities[i].Value };
            used.Add(personalities[i]);
        }

        var options = new Dictionary<string, string>(plan.Configuration.Options ?? new Dictionary<string, string>());
        foreach (var wish in pending.Where(w => w.Kind == WishKind.Option && setup?.Options?.ContainsKey(w.Value) != true).Take(OptionsPerMatch))
        {
            options[wish.Value] = "true";
            used.Add(wish);
        }

        // In the order they were made, for the announcement.
        used = [.. pending.Where(used.Contains)];
        return (plan with
        {
            Seats = seats,
            Configuration = plan.Configuration with { Options = options },
            // A ranked match compares models with the neutral personality only.
            Ranked = plan.Ranked && personalities.Count == 0,
        }, used);
    }

    /// <summary>The match numbered so took these wishes in: they leave the queue, and whoever listens hears it.</summary>
    public async Task GrantAsync(IReadOnlyList<ViewerWish> used, long matchNumber, CancellationToken ct = default)
    {
        if (used.Count == 0)
            return;
        lock (_lock)
            foreach (var wish in used)
                _pending.Remove(wish);
        await SaveAsync(ct);
        if (Granted is { } granted)
            foreach (var handler in granted.GetInvocationList().Cast<Func<GrantedWishes, Task>>())
                await handler(new GrantedWishes(matchNumber, used));
    }

    private async Task SaveAsync(CancellationToken ct)
    {
        if (contexts is null || store is null)
            return;
        string json;
        lock (_lock)
            json = JsonSerializer.Serialize(_pending);
        await store.EnsureCreatedAsync(ct);
        await using var db = await contexts.CreateDbContextAsync(ct);
        var saved = await db.Settings.FirstOrDefaultAsync(s => s.Key == SettingKey, ct);
        if (saved is null)
            db.Settings.Add(saved = new SettingEntity { Key = SettingKey });
        saved.Value = json;
        saved.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync(ct);
    }
}
