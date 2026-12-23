using System.Text.Json;
using AiArena.Orchestration.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AiArena.Orchestration;

/// <summary>Volumes of the stream page, from 0 (off) to 100: the background music and the effects.</summary>
public sealed record StreamSound(int Music, int Effects);

/// <summary>
/// The stream's volumes, which an administrator changes while the channel runs: the stream page
/// reads them with the channel. Kept in the database, across restarts.
/// </summary>
public sealed class StreamSoundService(IDbContextFactory<ArenaDbContext> contexts, MatchStore store)
{
    public const string SettingKey = "stream-sound";
    public static readonly StreamSound Default = new(60, 60);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public StreamSound Current { get; private set; } = Default;

    /// <summary>Takes the volumes saved in the database, if any.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        await store.EnsureCreatedAsync(ct);
        await using var db = await contexts.CreateDbContextAsync(ct);
        var saved = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == SettingKey, ct);
        if (saved is not null && JsonSerializer.Deserialize<StreamSound>(saved.Value, Json) is { } sound && IsValid(sound))
            Current = sound;
    }

    /// <summary>Saves and applies the volumes. False when one is out of range.</summary>
    public async Task<bool> SaveAsync(StreamSound sound, DateTime now, CancellationToken ct = default)
    {
        if (!IsValid(sound))
            return false;
        await store.EnsureCreatedAsync(ct);
        await using var db = await contexts.CreateDbContextAsync(ct);
        var saved = await db.Settings.FirstOrDefaultAsync(s => s.Key == SettingKey, ct);
        if (saved is null)
            db.Settings.Add(saved = new SettingEntity { Key = SettingKey });
        saved.Value = JsonSerializer.Serialize(sound, Json);
        saved.UpdatedAt = now;
        await db.SaveChangesAsync(ct);
        Current = sound;
        return true;
    }

    private static bool IsValid(StreamSound sound) => sound.Music is >= 0 and <= 100 && sound.Effects is >= 0 and <= 100;
}
