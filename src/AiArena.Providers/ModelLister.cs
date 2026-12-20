using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Anthropic;

namespace AiArena.Providers;

/// <summary>
/// A model a provider offers for chat, with its price in USD per million tokens when one is
/// found, and where it was found: "provider" (published with the list), "catalog" (built in),
/// "openrouter" (OpenRouter's public price list, for the same model). Null when unknown.
/// </summary>
public sealed record ProviderModel(string Spec, string Id, decimal? InputPerMTok, decimal? OutputPerMTok, string? PriceSource = null);

/// <summary>
/// Asks each provider which models it offers, so the roster can be edited without a list to
/// maintain. Results are cached for an hour per provider. Needs the provider's API key.
/// </summary>
public sealed class ModelLister(HttpClient http, PricingCatalog pricing, TimeProvider? time = null)
{
    private static readonly TimeSpan CacheFor = TimeSpan.FromHours(1);
    public const string OpenRouterModelsUrl = "https://openrouter.ai/api/v1/models";

    /// <summary>OpenRouter's name for each provider's models: "mistralai/mistral-small-2603".</summary>
    private static readonly Dictionary<string, string> OpenRouterVendors = new()
    {
        ["anthropic"] = "anthropic", ["openai"] = "openai", ["gemini"] = "google", ["deepseek"] = "deepseek", ["mistral"] = "mistralai",
        ["xai"] = "x-ai", ["meta"] = "meta-llama", ["alibaba"] = "qwen", ["microsoft"] = "microsoft",
    };

    private (DateTimeOffset At, Dictionary<string, (decimal Input, decimal Output)> Prices)? _openRouter;
    private readonly ConcurrentDictionary<string, (DateTimeOffset At, IReadOnlyList<ProviderModel> Models)> _cache = new();
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async Task<IReadOnlyList<ProviderModel>> ListAsync(string provider, CancellationToken ct = default)
    {
        provider = provider.ToLowerInvariant();
        if (!ChatModelFactory.Providers.Contains(provider))
            throw new ArgumentException($"Unknown provider '{provider}'.");
        if (!ChatModelFactory.HasKey(provider))
            throw new InvalidOperationException($"No API key for '{provider}' on this server.");
        if (_cache.TryGetValue(provider, out var cached) && _time.GetUtcNow() - cached.At < CacheFor)
            return cached.Models;

        var listed = provider switch
        {
            "anthropic" => await AnthropicAsync(ct),
            "gemini" => await GeminiAsync(ct),
            "mistral" => await CompatibleAsync("https://api.mistral.ai/v1", "MISTRAL_API_KEY", ct),
            "openai" => await CompatibleAsync("https://api.openai.com/v1", "OPENAI_API_KEY", ct),
            "deepseek" => await CompatibleAsync("https://api.deepseek.com", "DEEPSEEK_API_KEY", ct),
            "openrouter" => await CompatibleAsync("https://openrouter.ai/api/v1", "OPENROUTER_API_KEY", ct),
            "xai" => await CompatibleAsync(ChatModelFactory.XaiUrl, "XAI_API_KEY", ct),
            "meta" => await CompatibleAsync(ChatModelFactory.MetaUrl, "LLAMA_API_KEY", ct),
            "alibaba" => await CompatibleAsync(ChatModelFactory.AlibabaBaseUrl!, "DASHSCOPE_API_KEY", ct),
            "microsoft" => await CompatibleAsync(ChatModelFactory.MicrosoftBaseUrl!, "AZURE_AI_API_KEY", ct),
            _ => [],
        };

        var openRouter = provider != "openrouter" && OpenRouterVendors.TryGetValue(provider, out var vendor)
            ? await OpenRouterPricesAsync(vendor, ct)
            : [];
        var models = listed
            .DistinctBy(m => m.Id, StringComparer.OrdinalIgnoreCase)
            .Select(m => Priced(provider, m, openRouter))
            .OrderBy(m => m.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();
        _cache[provider] = (_time.GetUtcNow(), models);
        return models;
    }

    /// <param name="Names">Other names of the same model (Mistral: the dated name and aliases), to look its price up.</param>
    private sealed record Listed(string Id, decimal? Input = null, decimal? Output = null, IReadOnlyList<string>? Names = null);

    /// <summary>
    /// The provider's own price first; then the catalog when it has this exact model; then
    /// OpenRouter's price for the same model under any of its names; last, the catalog's price
    /// for the model family (a newer or older version may cost something else).
    /// </summary>
    private ProviderModel Priced(string provider, Listed m, Dictionary<string, (decimal Input, decimal Output)> openRouter)
    {
        var spec = $"{provider}:{m.Id}";
        if (m.Input is { } input && m.Output is { } output)
            return new(spec, m.Id, input, output, "provider");
        if (pricing.FindExact(m.Id) is { } exact)
            return new(spec, m.Id, exact.InputPerMTok, exact.OutputPerMTok, "catalog");
        foreach (var name in new[] { m.Id }.Concat(m.Names ?? []))
            if (openRouter.TryGetValue(Normalize(name), out var price))
                return new(spec, m.Id, price.Input, price.Output, "openrouter");
        if (pricing.Find(m.Id) is { } family)
            return new(spec, m.Id, family.InputPerMTok, family.OutputPerMTok, "catalog");
        return new(spec, m.Id, null, null);
    }

    private static string Normalize(string id) => id.Trim().ToLowerInvariant().Replace('.', '-');

    /// <summary>OpenRouter's public price list (no key needed) for one vendor, by normalized model name. Empty if unreachable.</summary>
    private async Task<Dictionary<string, (decimal Input, decimal Output)>> OpenRouterPricesAsync(string vendor, CancellationToken ct)
    {
        if (_openRouter is not { } list || _time.GetUtcNow() - list.At >= CacheFor)
        {
            var prices = new Dictionary<string, (decimal, decimal)>();
            try
            {
                using var root = await GetAsync(OpenRouterModelsUrl, _ => { }, "openrouter", ct);
                if (root.RootElement.TryGetProperty("data", out var data))
                    foreach (var model in data.EnumerateArray())
                    {
                        // Variants such as ":free" or ":batch" have other prices.
                        // A zero price (free tier, non-text model) is not a price to cap spending with.
                        if (HttpJson.String(model, "id") is not { } id || id.Contains(':') || !model.TryGetProperty("pricing", out var p)
                            || PerMillion(HttpJson.String(p, "prompt")) is not { } input || input <= 0
                            || PerMillion(HttpJson.String(p, "completion")) is not { } output || output <= 0)
                            continue;
                        foreach (var name in new[] { id, HttpJson.String(model, "canonical_slug") }.OfType<string>())
                            prices.TryAdd(Normalize(name), (input, output));
                    }
            }
            catch (Exception e) when (e is HttpRequestException or ProviderException or JsonException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                // Prices stay unknown: the administrator can type them.
            }
            _openRouter = list = (_time.GetUtcNow(), prices);
        }
        var prefix = vendor + "/";
        return list.Prices.Where(p => p.Key.StartsWith(prefix, StringComparison.Ordinal))
            .ToDictionary(p => p.Key[prefix.Length..], p => p.Value);
    }

    private static async Task<List<Listed>> AnthropicAsync(CancellationToken ct)
    {
        // The SDK resolves credentials itself, as for chat.
        var client = new AnthropicClient();
        var page = await client.Models.List(cancellationToken: ct);
        return page.Items.Select(m => new Listed(m.ID)).ToList();
    }

    private async Task<List<Listed>> GeminiAsync(CancellationToken ct)
    {
        var key = Key("GEMINI_API_KEY", "GOOGLE_API_KEY");
        using var root = await GetAsync("https://generativelanguage.googleapis.com/v1beta/models?pageSize=1000",
            r => r.Headers.Add("x-goog-api-key", key), "gemini", ct);
        var models = new List<Listed>();
        if (!root.RootElement.TryGetProperty("models", out var list))
            return models;
        foreach (var model in list.EnumerateArray())
        {
            var chat = model.TryGetProperty("supportedGenerationMethods", out var methods)
                && methods.EnumerateArray().Any(x => x.GetString() == "generateContent");
            if (chat && HttpJson.String(model, "name") is { } name)
                models.Add(new Listed(name.StartsWith("models/") ? name["models/".Length..] : name));
        }
        return models;
    }

    /// <summary>OpenAI-style GET /models. Mistral flags chat models; OpenRouter gives prices per token.</summary>
    private async Task<List<Listed>> CompatibleAsync(string baseUrl, string keyVariable, CancellationToken ct)
    {
        var key = Key(keyVariable);
        using var root = await GetAsync($"{baseUrl.TrimEnd('/')}/models", r => r.Headers.Add("Authorization", $"Bearer {key}"), baseUrl, ct);
        var models = new List<Listed>();
        if (!root.RootElement.TryGetProperty("data", out var list))
            return models;
        foreach (var model in list.EnumerateArray())
        {
            if (HttpJson.String(model, "id") is not { } id)
                continue;
            if (model.TryGetProperty("capabilities", out var capabilities)
                && capabilities.TryGetProperty("completion_chat", out var chat) && chat.ValueKind == JsonValueKind.False)
                continue;
            var names = new List<string>();
            if (HttpJson.String(model, "name") is { } dated)
                names.Add(dated);
            if (model.TryGetProperty("aliases", out var aliases) && aliases.ValueKind == JsonValueKind.Array)
                names.AddRange(aliases.EnumerateArray().Where(a => a.ValueKind == JsonValueKind.String).Select(a => a.GetString()!));
            decimal? input = null, output = null;
            if (model.TryGetProperty("pricing", out var price))
            {
                input = PerMillion(HttpJson.String(price, "prompt"));
                output = PerMillion(HttpJson.String(price, "completion"));
            }
            models.Add(new Listed(id, input, output, names));
        }
        return models;
    }

    private static decimal? PerMillion(string? perToken) =>
        decimal.TryParse(perToken, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value >= 0
            ? Math.Round(value * 1_000_000m, 6)
            : null;

    private async Task<JsonDocument> GetAsync(string url, Action<HttpRequestMessage> authorize, string provider, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        authorize(request);
        using var response = await http.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        if (!response.IsSuccessStatusCode)
            throw new ProviderException($"{provider} returned {(int)response.StatusCode} when listing models.", response.StatusCode);
        return JsonDocument.Parse(text);
    }

    private static string Key(params string[] variables) =>
        variables.Select(Environment.GetEnvironmentVariable).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))
        ?? throw new InvalidOperationException($"Missing API key: set {string.Join(" or ", variables)}.");
}
