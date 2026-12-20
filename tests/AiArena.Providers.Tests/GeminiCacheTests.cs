using System.Net;
using AiArena.Core.Agents;
using AiArena.Core.Agents.Llm;
using AiArena.Providers;

namespace AiArena.Providers.Tests;

/// <summary>The explicit cache of the stable start of a Gemini prompt.</summary>
public class GeminiCacheTests
{
    private static readonly string Big = new('x', GeminiChatModel.MinCacheChars);

    private const string Answer = """
        {"candidates": [{"content": {"parts": [{"text": "{\"action\":\"wait\"}"}]}, "finishReason": "STOP"}],
         "usageMetadata": {"promptTokenCount": 5000, "candidatesTokenCount": 10, "cachedContentTokenCount": 4000},
         "modelVersion": "test-model"}
        """;

    private static string Created(string name, int tokens = 4000) =>
        $$"""{"name": "cachedContents/{{name}}", "usageMetadata": {"totalTokenCount": {{tokens}}}, "expireTime": "{{DateTimeOffset.UtcNow.AddMinutes(10):O}}"}""";

    private static PricingCatalog Pricing()
    {
        var pricing = new PricingCatalog();
        pricing.Set("test-model", new ModelPricing(1m, 2m, 0.1m, 1m));
        return pricing;
    }

    private static GeminiChatModel Model(FakeHandler handler) =>
        new(new HttpClient(handler), new GeminiOptions("test-model", "k", CacheStoragePerMTokHour: 1m), Pricing());

    private static ChatRequest Request(params string[] context) => new("SYSTEM", context, "INSTRUCTION", 100);

    [Fact]
    public async Task A_small_prompt_is_sent_whole_without_a_cache()
    {
        var handler = new FakeHandler((HttpStatusCode.OK, Answer));
        await Model(handler).CompleteAsync(Request("phase 1", "phase 2"), CancellationToken.None);

        var (request, _) = Assert.Single(handler.Requests);
        Assert.EndsWith(":generateContent", request.RequestUri!.ToString());
        Assert.Equal("SYSTEM", handler.LastJson.GetProperty("systemInstruction").GetProperty("parts")[0].GetProperty("text").GetString());
        Assert.False(handler.LastJson.TryGetProperty("cachedContent", out _));
    }

    [Fact]
    public async Task A_large_stable_start_is_cached_and_only_the_rest_is_sent()
    {
        var handler = new FakeHandler((HttpStatusCode.OK, Created("c1")), (HttpStatusCode.OK, Answer));
        var response = await Model(handler).CompleteAsync(Request(Big, "phase in progress"), CancellationToken.None);

        Assert.Equal(2, handler.Requests.Count);
        var create = System.Text.Json.JsonDocument.Parse(handler.Requests[0].Body).RootElement;
        Assert.EndsWith("/cachedContents", handler.Requests[0].Request.RequestUri!.ToString());
        Assert.Equal("models/test-model", create.GetProperty("model").GetString());
        Assert.Equal(Big, create.GetProperty("contents")[0].GetProperty("parts")[0].GetProperty("text").GetString());
        Assert.Equal("600s", create.GetProperty("ttl").GetString());

        var body = handler.LastJson;
        Assert.Equal("cachedContents/c1", body.GetProperty("cachedContent").GetString());
        Assert.False(body.TryGetProperty("systemInstruction", out _));
        var parts = body.GetProperty("contents")[0].GetProperty("parts");
        Assert.Equal(2, parts.GetArrayLength());
        Assert.Equal("phase in progress", parts[0].GetProperty("text").GetString());
        Assert.Equal("INSTRUCTION", parts[1].GetProperty("text").GetString());

        // 1000 input, 20 output, 4000 cache reads at 0.1, 4000 written at 1, 10 minutes of 4000 tokens at 1/h.
        Assert.Equal(4000, response.Usage.CacheWriteTokens);
        var tokens = (1000 * 1m + 10 * 2m + 4000 * 0.1m + 4000 * 1m) / 1_000_000m;
        var storage = 4000 * 1m * (10m / 60m) / 1_000_000m;
        Assert.Equal(tokens + storage, response.Usage.CostUsd, 9);
        Assert.Equal(1, response.Usage.Calls);
    }

    [Fact]
    public async Task The_cache_serves_the_next_calls_until_the_new_part_is_half_its_size()
    {
        var handler = new FakeHandler((HttpStatusCode.OK, Created("c1")), (HttpStatusCode.OK, Answer), (HttpStatusCode.OK, Answer));
        var model = Model(handler);
        await model.CompleteAsync(Request(Big, "phase 2"), CancellationToken.None);
        var second = await model.CompleteAsync(Request(Big, "phase 2", "phase 3"), CancellationToken.None);

        Assert.Equal(3, handler.Requests.Count);
        Assert.Equal("cachedContents/c1", handler.LastJson.GetProperty("cachedContent").GetString());
        Assert.Equal(3, handler.LastJson.GetProperty("contents")[0].GetProperty("parts").GetArrayLength());
        Assert.Equal(0, second.Usage.CacheWriteTokens);
    }

    [Fact]
    public async Task A_grown_start_replaces_the_cache_and_deletes_the_old_one()
    {
        var handler = new FakeHandler(
            (HttpStatusCode.OK, Created("c1")), (HttpStatusCode.OK, Answer),
            (HttpStatusCode.OK, Created("c2", 6000)), (HttpStatusCode.OK, "{}"), (HttpStatusCode.OK, Answer));
        var model = Model(handler);
        await model.CompleteAsync(Request(Big, "phase 2"), CancellationToken.None);
        await model.CompleteAsync(Request(Big, Big, "phase 3"), CancellationToken.None);

        Assert.Equal(HttpMethod.Delete, handler.Requests[3].Request.Method);
        Assert.EndsWith("/cachedContents/c1", handler.Requests[3].Request.RequestUri!.ToString());
        Assert.Equal("cachedContents/c2", handler.LastJson.GetProperty("cachedContent").GetString());
    }

    [Fact]
    public async Task A_changed_system_prompt_drops_the_cache()
    {
        var handler = new FakeHandler(
            (HttpStatusCode.OK, Created("c1")), (HttpStatusCode.OK, Answer),
            (HttpStatusCode.OK, "{}"), (HttpStatusCode.OK, Created("c2")), (HttpStatusCode.OK, Answer));
        var model = Model(handler);
        await model.CompleteAsync(Request(Big, "phase 2"), CancellationToken.None);
        await model.CompleteAsync(new ChatRequest("SYSTEM with lovers", [Big, "phase 2"], "INSTRUCTION", 100), CancellationToken.None);

        Assert.Equal(HttpMethod.Delete, handler.Requests[2].Request.Method);
        Assert.Equal("cachedContents/c2", handler.LastJson.GetProperty("cachedContent").GetString());
    }

    [Fact]
    public async Task A_failed_creation_falls_back_to_the_whole_prompt()
    {
        var handler = new FakeHandler((HttpStatusCode.BadRequest, """{"error": "too small"}"""), (HttpStatusCode.OK, Answer));
        var response = await Model(handler).CompleteAsync(Request(Big, "phase 2"), CancellationToken.None);

        Assert.Equal("{\"action\":\"wait\"}", response.Text);
        Assert.Equal("SYSTEM", handler.LastJson.GetProperty("systemInstruction").GetProperty("parts")[0].GetProperty("text").GetString());
        Assert.Equal(0, response.Usage.CacheWriteTokens);
    }

    [Fact]
    public async Task After_a_failed_creation_it_waits_for_a_start_twice_as_long()
    {
        var handler = new FakeHandler(
            (HttpStatusCode.BadRequest, """{"error": "too small"}"""), (HttpStatusCode.OK, Answer),
            (HttpStatusCode.OK, Answer),
            (HttpStatusCode.OK, Created("c1")), (HttpStatusCode.OK, Answer));
        var model = Model(handler);
        await model.CompleteAsync(Request(Big, "phase 2"), CancellationToken.None);
        await model.CompleteAsync(Request(Big, "phase 2", "phase 3"), CancellationToken.None);
        Assert.Equal(3, handler.Requests.Count); // no second try yet
        await model.CompleteAsync(Request(Big, Big, Big, "phase 4"), CancellationToken.None);

        Assert.EndsWith("/cachedContents", handler.Requests[3].Request.RequestUri!.ToString());
        Assert.Equal("cachedContents/c1", handler.LastJson.GetProperty("cachedContent").GetString());
    }

    [Fact]
    public async Task A_lost_cache_is_retried_without_it()
    {
        var handler = new FakeHandler(
            (HttpStatusCode.OK, Created("c1")), (HttpStatusCode.OK, Answer),
            (HttpStatusCode.NotFound, """{"error": "cache not found"}"""), (HttpStatusCode.OK, Answer));
        var model = Model(handler);
        await model.CompleteAsync(Request(Big, "phase 2"), CancellationToken.None);
        var response = await model.CompleteAsync(Request(Big, "phase 2", "phase 3"), CancellationToken.None);

        Assert.Equal("{\"action\":\"wait\"}", response.Text);
        Assert.False(handler.LastJson.TryGetProperty("cachedContent", out _));
    }

    [Fact]
    public async Task A_price_without_a_cache_rate_bills_cached_tokens_at_a_tenth_of_input()
    {
        var pricing = new PricingCatalog();
        pricing.Set("test-model", new ModelPricing(1m, 2m)); // as typed in the roster
        var handler = new FakeHandler((HttpStatusCode.OK, Answer));
        var response = await new GeminiChatModel(new HttpClient(handler), new GeminiOptions("test-model", "k"), pricing)
            .CompleteAsync(Request("phase 1", "phase 2"), CancellationToken.None);

        Assert.Equal((1000 * 1m + 10 * 2m + 4000 * 0.1m) / 1_000_000m, response.Usage.CostUsd, 9);
    }

    [Fact]
    public async Task Turned_off_it_never_creates_a_cache()
    {
        var handler = new FakeHandler((HttpStatusCode.OK, Answer));
        var model = new GeminiChatModel(new HttpClient(handler), new GeminiOptions("test-model", "k", CacheContext: false), Pricing());
        await model.CompleteAsync(Request(Big, "phase 2"), CancellationToken.None);
        Assert.Single(handler.Requests);
    }
}
