using System.Text.Json;
using AiArena.Orchestration.Persistence;
using Microsoft.EntityFrameworkCore;

namespace AiArena.Orchestration;

/// <summary>
/// The code this server runs: the commit it was deployed from. Each match and each evaluation
/// run keeps it, so that reports can say what a change of code did.
/// </summary>
/// <param name="Id">Short commit id, or "dev" when the server was not deployed by the scripts.</param>
/// <param name="Subject">First line of the commit message.</param>
public sealed record ArenaVersion(string Id, string? Subject = null, DateTime? CommittedAt = null)
{
    public const string FileName = "version.json";
    public static readonly ArenaVersion Dev = new("dev");

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Reads <see cref="FileName"/>, written next to the server by the deployment
    /// (scripts/deploy-vps.ps1, .github/workflows/deploy.yml). <see cref="Dev"/> when absent or unreadable.
    /// </summary>
    public static ArenaVersion Load(string directory)
    {
        try
        {
            var path = Path.Combine(directory, FileName);
            if (File.Exists(path) && JsonSerializer.Deserialize<ArenaVersion>(File.ReadAllText(path), Json) is { Id.Length: > 0 } version)
                return version with
                {
                    Id = version.Id.Trim()[..Math.Min(version.Id.Trim().Length, 40)],
                    Subject = version.Subject is { Length: > 300 } s ? s[..300] : version.Subject,
                    CommittedAt = version.CommittedAt?.ToUniversalTime(),
                };
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
        }
        return Dev;
    }

    /// <summary>Remembers this version and when it was first seen running.</summary>
    public async Task RegisterAsync(IDbContextFactory<ArenaDbContext> contexts, MatchStore store, DateTime now, CancellationToken ct = default)
    {
        await store.EnsureCreatedAsync(ct);
        await using var db = await contexts.CreateDbContextAsync(ct);
        var saved = await db.Versions.FirstOrDefaultAsync(v => v.Id == Id, ct);
        if (saved is null)
            db.Versions.Add(new ArenaVersionEntity { Id = Id, Subject = Subject, CommittedAt = CommittedAt, FirstSeenAt = now, LastSeenAt = now });
        else
        {
            saved.Subject ??= Subject;
            saved.LastSeenAt = now;
        }
        await db.SaveChangesAsync(ct);
    }
}
