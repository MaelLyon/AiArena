namespace AiArena.Core.Agents;

/// <summary>
/// Tokens consumed by one or more model calls, and their cost. <see cref="InputTokens"/> counts
/// only uncached input; cache reads and writes are counted apart because they are priced apart.
/// <see cref="CostUsd"/> only covers priced calls: <see cref="UnpricedCalls"/> says how many
/// calls used a model with no configured price, whose cost is therefore missing.
/// </summary>
public sealed record ModelUsage(
    long InputTokens = 0,
    long OutputTokens = 0,
    long CacheReadTokens = 0,
    long CacheWriteTokens = 0,
    decimal CostUsd = 0m,
    int Calls = 0,
    int UnpricedCalls = 0)
{
    public static readonly ModelUsage None = new();

    /// <summary>True when every call had a known price, so <see cref="CostUsd"/> is the full cost.</summary>
    public bool IsPriced => UnpricedCalls == 0;

    public ModelUsage Add(ModelUsage? other) => other is null
        ? this
        : new ModelUsage(
            InputTokens + other.InputTokens,
            OutputTokens + other.OutputTokens,
            CacheReadTokens + other.CacheReadTokens,
            CacheWriteTokens + other.CacheWriteTokens,
            CostUsd + other.CostUsd,
            Calls + other.Calls,
            UnpricedCalls + other.UnpricedCalls);

    public static ModelUsage Sum(IEnumerable<ModelUsage?> usages) =>
        usages.Aggregate(None, (total, usage) => total.Add(usage));
}

/// <summary>Price of a model in USD per million tokens.</summary>
public sealed record ModelPricing(
    decimal InputPerMTok,
    decimal OutputPerMTok,
    decimal? CacheReadPerMTok = null,
    decimal? CacheWritePerMTok = null)
{
    public decimal Cost(long input, long output, long cacheRead, long cacheWrite) =>
        (input * InputPerMTok
         + output * OutputPerMTok
         + cacheRead * (CacheReadPerMTok ?? InputPerMTok)
         + cacheWrite * (CacheWritePerMTok ?? InputPerMTok)) / 1_000_000m;
}
