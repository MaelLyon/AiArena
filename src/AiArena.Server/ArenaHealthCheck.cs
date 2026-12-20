using AiArena.Orchestration;
using AiArena.Orchestration.Persistence;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace AiArena.Server;

/// <summary>
/// Unhealthy when the database cannot be read, or when the generator or the channel has
/// shown no sign of life for too long. App Service restarts an instance that stays
/// unhealthy, and an interrupted match is then resumed.
/// </summary>
public sealed class ArenaHealthCheck(MatchStore store, ArenaMetrics metrics, TimeProvider time, IConfiguration configuration) : IHealthCheck
{
    /// <summary>A batch of decisions can take minutes (timeouts and retries); a cycle waits at most IdlePollInterval.</summary>
    public static readonly TimeSpan GeneratorSilence = TimeSpan.FromMinutes(20);

    /// <summary>The channel beats at every item or every idle poll.</summary>
    public static readonly TimeSpan ChannelSilence = TimeSpan.FromMinutes(3);

    private readonly DateTimeOffset _started = time.GetUtcNow();

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default)
    {
        try
        {
            await store.CountAsync(MatchStatus.Running, ct);
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("Database unreachable.", ex);
        }

        var now = time.GetUtcNow();
        var data = new Dictionary<string, object>
        {
            ["lastGeneratorBeat"] = metrics.LastGeneratorBeat?.ToString("O") ?? "none",
            ["lastChannelBeat"] = metrics.LastChannelBeat?.ToString("O") ?? "none",
        };

        if (configuration.GetValue("Arena:HostOrchestrator", true) && Silent(metrics.LastGeneratorBeat, GeneratorSilence, now))
            return HealthCheckResult.Unhealthy("The match generator is stuck.", data: data);
        if (Silent(metrics.LastChannelBeat, ChannelSilence, now))
            return HealthCheckResult.Unhealthy("The channel is stuck.", data: data);
        return HealthCheckResult.Healthy(data: data);
    }

    private bool Silent(DateTimeOffset? lastBeat, TimeSpan limit, DateTimeOffset now) =>
        now - (lastBeat ?? _started) > limit;
}
