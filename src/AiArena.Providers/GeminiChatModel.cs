using System.Text.Json;
using System.Text.Json.Nodes;
using AiArena.Core.Agents;
using AiArena.Core.Agents.Llm;

namespace AiArena.Providers;

/// <param name="CacheContext">
/// Stores the stable start of the prompt (system prompt and finished phases) as an explicit
/// cache, see <see cref="GeminiChatModel"/>. Off: every call sends the whole prompt.
/// </param>
/// <param name="CacheStoragePerMTokHour">
/// Price of keeping cached tokens, in USD per million tokens per hour. Google AI Studio's Flash
/// rate (December 2026, not confirmed for every model): check ai.google.dev/pricing.
/// </param>
/// <param name="CacheReadShare">
/// Cached tokens cost this share of the input price when the model's price sets no cache read
/// rate (prices typed in the roster set none). Google bills them about a tenth of input; not
/// confirmed for every model.
/// </param>
public sealed record GeminiOptions(
    string Model,
    string ApiKey,
    Uri? BaseUrl = null,
    bool CacheContext = true,
    decimal CacheStoragePerMTokHour = 1.00m,
    decimal CacheReadShare = 0.10m)
{
    public Uri Endpoint => BaseUrl ?? new Uri("https://generativelanguage.googleapis.com/v1beta");
}

/// <summary>
/// Google Gemini through the generateContent REST API.
/// <para>
/// Gemini's implicit cache only serves a request repeated word for word, and a player's prompt
/// grows at every decision. So this model keeps an explicit cache (cachedContents) of the
/// stable start of the prompt: the system prompt and every context segment but the last (the
/// phase in progress). Each call then sends only the cache's name, the newer segments and the
/// instruction. A new cache replaces the old one once the newer segments reach half its size,
/// so caches are rebuilt a few times per match, not at every phase. Too small a start is never
/// cached: creating it would cost more than it saves. Any cache failure falls back to the plain
/// request; the cost of creating and keeping caches is added to the call that needed them.
/// </para>
/// One instance serves one seat: calls are serialized, and the cache is its own.
/// </summary>
public sealed class GeminiChatModel(HttpClient http, GeminiOptions options, PricingCatalog pricing) : IChatModel
{
    /// <summary>
    /// Below this many characters (about 2,000 tokens), no cache: Google refuses less than 1,024
    /// tokens, and a small cache saves little. Above it, one reuse already pays for the cache.
    /// </summary>
    public const int MinCacheChars = 8_000;

    /// <summary>A cache lives this long after its last use; each use extends it when it runs low.</summary>
    public static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan ExtendBelow = TimeSpan.FromMinutes(4);


    private readonly SemaphoreSlim _gate = new(1, 1);
    private Cache? _cache;
    // After a failed creation, the next try waits for a start twice as long.
    private int _retryChars;

    private sealed record Cache(string Name, string System, string[] Segments, int Chars, long Tokens, DateTimeOffset Expires);

    public string Provider => "gemini";
    public string Model => options.Model;

    public async Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var (cache, written, storage) = options.CacheContext
                ? await PrepareCacheAsync(request, cancellationToken)
                : (null, 0L, 0m);
            try
            {
                return await GenerateAsync(request, cache, written, storage, cancellationToken);
            }
            catch (ProviderException) when (cache is not null)
            {
                // The cache may have expired or been removed: answer without it.
                _cache = null;
                return await GenerateAsync(request, null, written, storage, cancellationToken);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<ChatResponse> GenerateAsync(
        ChatRequest request, Cache? cache, long written, decimal storage, CancellationToken cancellationToken)
    {
        var parts = new JsonArray();
        foreach (var segment in request.Context.Skip(cache?.Segments.Length ?? 0).Append(request.Instruction))
            parts.Add(new JsonObject { ["text"] = segment });

        var body = new JsonObject
        {
            ["contents"] = new JsonArray { new JsonObject { ["role"] = "user", ["parts"] = parts } },
            ["generationConfig"] = new JsonObject
            {
                ["maxOutputTokens"] = request.MaxOutputTokens,
                ["responseMimeType"] = "application/json",
            },
        };
        // A cached system prompt lives in the cache: the request must not repeat it.
        if (cache is null)
            body["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray { new JsonObject { ["text"] = request.System } } };
        else
            body["cachedContent"] = cache.Name;

        using var document = await HttpJson.PostAsync(http, Url($"models/{Uri.EscapeDataString(options.Model)}:generateContent"), body,
            Headers, Provider, cancellationToken);

        var root = document.RootElement;
        var text = "";
        string? finish = null;
        if (root.TryGetProperty("candidates", out var candidates) && candidates.GetArrayLength() > 0)
        {
            var candidate = candidates[0];
            finish = HttpJson.String(candidate, "finishReason");
            if (candidate.TryGetProperty("content", out var content) && content.TryGetProperty("parts", out var answer))
                text = string.Concat(answer.EnumerateArray()
                    .Where(p => !(p.TryGetProperty("thought", out var thought) && thought.ValueKind == JsonValueKind.True))
                    .Select(p => HttpJson.String(p, "text") ?? ""));
        }

        var usageMetadata = root.TryGetProperty("usageMetadata", out var u) ? u : default;
        var prompt = HttpJson.Long(usageMetadata, "promptTokenCount");
        var cached = HttpJson.Long(usageMetadata, "cachedContentTokenCount");
        // Thinking tokens are billed as output.
        var output = HttpJson.Long(usageMetadata, "candidatesTokenCount") + HttpJson.Long(usageMetadata, "thoughtsTokenCount");
        var model = HttpJson.String(root, "modelVersion") ?? options.Model;

        // Creating a cache is billed as input (cache write), keeping it by the hour.
        var key = pricing.PriceKey(options.Model, model);
        var usage = pricing.Find(key) is { } price
            ? new ModelUsage(prompt - cached, output, cached, written,
                WithCacheRate(price).Cost(prompt - cached, output, cached, written) + storage, 1)
            : pricing.Usage(key, prompt - cached, output, cached, written);

        var blocked = finish is "SAFETY" or "PROHIBITED_CONTENT" or "BLOCKLIST" or "RECITATION"
            || root.TryGetProperty("promptFeedback", out var feedback) && feedback.TryGetProperty("blockReason", out _);
        return new ChatResponse(text, usage, model, blocked ? "refusal" : finish);
    }

    /// <summary>
    /// The cache to answer with, if any, and what was spent on caches for this call: tokens
    /// written and storage in USD.
    /// </summary>
    private async Task<(Cache? Cache, long Written, decimal Storage)> PrepareCacheAsync(ChatRequest request, CancellationToken cancellationToken)
    {
        // Every segment but the last: the phase in progress still grows.
        var stable = request.Context.Take(Math.Max(0, request.Context.Count - 1)).ToArray();
        var now = DateTimeOffset.UtcNow;
        var current = _cache is { } c && c.Expires > now + TimeSpan.FromSeconds(30) && Covers(c, request.System, stable) ? c : null;
        if (current is null && _cache is not null)
            await DeleteAsync(_cache, cancellationToken);
        _cache = current;

        var stableChars = request.System.Length + stable.Sum(s => s.Length);
        var newer = current is null ? stableChars : stableChars - current.Chars;
        var rebuild = current is null ? stableChars >= MinCacheChars : newer * 2 >= current.Chars;
        if (rebuild && stableChars >= _retryChars)
        {
            var created = await CreateAsync(request.System, stable, stableChars, cancellationToken);
            if (created is not null)
            {
                if (current is not null)
                    await DeleteAsync(current, cancellationToken);
                _cache = created;
                return (created, created.Tokens, StorageCost(created.Tokens, CacheTtl));
            }
        }

        if (current is null)
            return (null, 0, 0m);
        if (current.Expires - now >= ExtendBelow)
            return (current, 0, 0m);

        var extended = await ExtendAsync(current, cancellationToken);
        _cache = extended;
        return extended is null ? (null, 0, 0m) : (extended, 0, StorageCost(extended.Tokens, extended.Expires - current.Expires));
    }

    /// <summary>True when the cache holds exactly this system prompt and the first segments of these.</summary>
    private static bool Covers(Cache cache, string system, string[] stable) =>
        cache.System == system && cache.Segments.Length <= stable.Length && cache.Segments.SequenceEqual(stable.Take(cache.Segments.Length));

    private async Task<Cache?> CreateAsync(string system, string[] segments, int chars, CancellationToken cancellationToken)
    {
        var parts = new JsonArray();
        foreach (var segment in segments)
            parts.Add(new JsonObject { ["text"] = segment });
        var body = new JsonObject
        {
            ["model"] = $"models/{options.Model}",
            ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray { new JsonObject { ["text"] = system } } },
            ["ttl"] = $"{(int)CacheTtl.TotalSeconds}s",
        };
        if (segments.Length > 0)
            body["contents"] = new JsonArray { new JsonObject { ["role"] = "user", ["parts"] = parts } };
        try
        {
            using var document = await HttpJson.PostAsync(http, Url("cachedContents"), body, Headers, Provider, cancellationToken);
            var root = document.RootElement;
            var name = HttpJson.String(root, "name");
            if (name is null)
                throw new ProviderException($"{Provider} created a cache without a name.");
            var tokens = root.TryGetProperty("usageMetadata", out var usage) ? HttpJson.Long(usage, "totalTokenCount") : 0;
            _retryChars = 0;
            return new Cache(name, system, segments, chars, tokens, Expiry(root, CacheTtl));
        }
        catch (ProviderException)
        {
            // Too small for this model, or caching not offered: the plain request still works.
            _retryChars = chars * 2;
            return null;
        }
    }

    private async Task<Cache?> ExtendAsync(Cache cache, CancellationToken cancellationToken)
    {
        try
        {
            using var document = await HttpJson.SendAsync(http, HttpMethod.Patch, Url($"{cache.Name}?updateMask=ttl"),
                new JsonObject { ["ttl"] = $"{(int)CacheTtl.TotalSeconds}s" }, Headers, Provider, cancellationToken);
            return cache with { Expires = Expiry(document.RootElement, CacheTtl) };
        }
        catch (ProviderException)
        {
            return null;
        }
    }

    /// <summary>Best effort: a cache left behind expires on its own.</summary>
    private async Task DeleteAsync(Cache cache, CancellationToken cancellationToken)
    {
        try
        {
            using var _ = await HttpJson.SendAsync(http, HttpMethod.Delete, Url(cache.Name), null, Headers, Provider, cancellationToken);
        }
        catch (ProviderException)
        {
        }
    }

    private ModelPricing WithCacheRate(ModelPricing price) =>
        price.CacheReadPerMTok is null ? price with { CacheReadPerMTok = price.InputPerMTok * options.CacheReadShare } : price;

    private decimal StorageCost(long tokens, TimeSpan time) =>
        time <= TimeSpan.Zero ? 0m : tokens * options.CacheStoragePerMTokHour * (decimal)time.TotalHours / 1_000_000m;

    private static DateTimeOffset Expiry(JsonElement root, TimeSpan ttl) =>
        HttpJson.String(root, "expireTime") is { } text && DateTimeOffset.TryParse(text, out var time) ? time : DateTimeOffset.UtcNow + ttl;

    private Uri Url(string path) => new($"{options.Endpoint.ToString().TrimEnd('/')}/{path}");

    private void Headers(System.Net.Http.Headers.HttpRequestHeaders headers) => headers.Add("x-goog-api-key", options.ApiKey);
}
