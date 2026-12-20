using System.Text.Json;
using AiArena.Core.Agents;

namespace AiArena.Providers;

/// <summary>
/// Model prices in USD per million tokens, by model id. Anthropic prices and a few others are
/// built in; add the rest (and keep all of them current) through a JSON file, see <see cref="LoadOverrides"/>.
/// A model with no price still runs: its usage is recorded and its cost reported as unknown.
/// </summary>
public sealed class PricingCatalog
{
    private readonly Dictionary<string, ModelPricing> _prices = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Anthropic first-party prices (cache writes at the 5-minute TTL rate, 1.25 × input), and
    /// Google AI Studio paid-tier prices (implicit caching: no write surcharge), and Mistral
    /// La Plateforme prices (December 2026). Mistral answers with dated ids such as
    /// "mistral-small-2603", matched here by prefix.
    /// </summary>
    public static PricingCatalog CreateDefault()
    {
        var catalog = new PricingCatalog();
        catalog.Set("claude-fable-5-2", new ModelPricing(8m, 40m, 0.20m, 10m));
        catalog.Set("claude-opus-5-5", new ModelPricing(4m, 20m, 0.20m, 5m));
        catalog.Set("claude-opus-5", new ModelPricing(5m, 25m, 0.50m, 6.25m));
        catalog.Set("claude-opus-4-8", new ModelPricing(5m, 25m, 0.50m, 6.25m));
        catalog.Set("claude-sonnet-5-5", new ModelPricing(2m, 10m, 0.10m, 2.50m));
        catalog.Set("claude-sonnet-5", new ModelPricing(2m, 10m, 0.20m, 2.50m));
        catalog.Set("claude-sonnet-4-6", new ModelPricing(3m, 15m, 0.30m, 3.75m));
        catalog.Set("claude-haiku-5-5", new ModelPricing(0.10m, 0.50m, 0.01m, 0.125m));
        catalog.Set("claude-haiku-4-5", new ModelPricing(1m, 5m, 0.10m, 1.25m));
        catalog.Set("gemini-3.1-flash-lite", new ModelPricing(0.25m, 1.50m, 0.025m, 0.25m));
        catalog.Set("mistral-small", new ModelPricing(0.15m, 0.60m));
        catalog.Set("mistral-large", new ModelPricing(0.70m, 2.10m, 0.07m));
        // DeepSeek peak-hour rates (off-peak is cheaper), so the budget never underestimates.
        // Not confirmed by an official page: check platform.deepseek.com and override with
        // Arena:PricingFile or the roster editor if they differ.
        catalog.Set("deepseek-flash", new ModelPricing(0.30m, 1.20m));
        catalog.Set("deepseek-v4-pro", new ModelPricing(1.32m, 3.96m));
        return catalog;
    }

    public void Set(string model, ModelPricing pricing) => _prices[model] = pricing;

    /// <summary>Every priced model id.</summary>
    public IReadOnlyCollection<string> Models => _prices.Keys;

    /// <summary>The price of exactly this model id, without guessing from a family name.</summary>
    public ModelPricing? FindExact(string model) => _prices.GetValueOrDefault(model);

    /// <summary>
    /// Which id to price a call by: the requested model when its exact price is set (as the
    /// administrator chose it), else the id the provider answered with when it is priced, else
    /// the requested one. An alias answered with another name is then never left unpriced.
    /// </summary>
    public string PriceKey(string requested, string answered) =>
        FindExact(requested) is not null || Find(answered) is null ? requested : answered;

    public ModelPricing? Find(string model)
    {
        if (_prices.TryGetValue(model, out var pricing))
            return pricing;
        // Providers sometimes answer with a dated or prefixed id ("models/x", "x-2026-01-01").
        var match = _prices.Keys
            .Where(k => model.Contains(k, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(k => k.Length)
            .FirstOrDefault();
        return match is null ? null : _prices[match];
    }

    public ModelUsage Usage(string model, long input, long output, long cacheRead, long cacheWrite) =>
        Find(model) is { } pricing
            ? new(input, output, cacheRead, cacheWrite, pricing.Cost(input, output, cacheRead, cacheWrite), 1)
            : new(input, output, cacheRead, cacheWrite, 0m, 1, UnpricedCalls: 1);

    /// <summary>
    /// Reads {"model-id": {"inputPerMTok": 1.0, "outputPerMTok": 4.0, "cacheReadPerMTok": 0.1, "cacheWritePerMTok": 1.25}}.
    /// Entries replace built-in prices.
    /// </summary>
    public void LoadOverrides(string path)
    {
        var entries = JsonSerializer.Deserialize<Dictionary<string, ModelPricing>>(
            File.ReadAllText(path), new JsonSerializerOptions(JsonSerializerDefaults.Web))
            ?? throw new InvalidDataException($"Empty pricing file: {path}");
        foreach (var (model, pricing) in entries)
            Set(model, pricing);
    }
}
