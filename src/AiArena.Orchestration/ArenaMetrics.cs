using System.Diagnostics.Metrics;

namespace AiArena.Orchestration;

/// <summary>
/// Counters for monitoring (exported to Application Insights by the server) and heartbeats
/// that health checks use to detect a stuck generator or channel.
/// </summary>
public sealed class ArenaMetrics : IDisposable
{
    public const string MeterName = "AiArena";

    private readonly Meter _meter = new(MeterName);
    private readonly Counter<long> _matches;
    private readonly Counter<double> _cost;
    private readonly Counter<long> _decisions;
    private readonly Counter<long> _fallbacks;
    private readonly Histogram<double> _matchSeconds;
    private readonly Counter<long> _broadcasts;
    private long _generatorBeat;
    private long _channelBeat;

    public ArenaMetrics()
    {
        _matches = _meter.CreateCounter<long>("arena.matches", description: "Matches finished, by outcome.");
        _cost = _meter.CreateCounter<double>("arena.cost", unit: "USD", description: "Known model cost, by model.");
        _decisions = _meter.CreateCounter<long>("arena.decisions", description: "Decisions taken, by model.");
        _fallbacks = _meter.CreateCounter<long>("arena.fallbacks", description: "Decisions with no valid answer, by model.");
        _matchSeconds = _meter.CreateHistogram<double>("arena.match.duration", unit: "s", description: "Real time to generate a match.");
        _broadcasts = _meter.CreateCounter<long>("arena.broadcasts", description: "Matches put on air, new or replayed.");
    }

    public void MatchFinished(string outcome, TimeSpan duration)
    {
        _matches.Add(1, new KeyValuePair<string, object?>("outcome", outcome));
        _matchSeconds.Record(duration.TotalSeconds);
    }

    public void Decisions(string model, int count, int fallbacks, decimal costUsd)
    {
        var tag = new KeyValuePair<string, object?>("model", model);
        _decisions.Add(count, tag);
        if (fallbacks > 0)
            _fallbacks.Add(fallbacks, tag);
        if (costUsd > 0)
            _cost.Add((double)costUsd, tag);
    }

    public void Broadcast(bool replay) => _broadcasts.Add(1, new KeyValuePair<string, object?>("replay", replay));

    /// <summary>The generator is alive: a cycle ended or a batch of decisions was saved.</summary>
    public void GeneratorBeat(DateTimeOffset now) => Interlocked.Exchange(ref _generatorBeat, now.UtcTicks);

    /// <summary>The channel is alive: items aired, or it checked for something to air.</summary>
    public void ChannelBeat(DateTimeOffset now) => Interlocked.Exchange(ref _channelBeat, now.UtcTicks);

    public DateTimeOffset? LastGeneratorBeat => Read(ref _generatorBeat);
    public DateTimeOffset? LastChannelBeat => Read(ref _channelBeat);

    private static DateTimeOffset? Read(ref long ticks)
    {
        var value = Interlocked.Read(ref ticks);
        return value == 0 ? null : new DateTimeOffset(value, TimeSpan.Zero);
    }

    public void Dispose() => _meter.Dispose();
}
