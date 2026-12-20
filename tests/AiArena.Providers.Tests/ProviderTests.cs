using System.Net;
using System.Text;
using System.Text.Json;
using AiArena.Core.Agents;
using AiArena.Core.Agents.Llm;
using AiArena.Providers;
using Anthropic;

namespace AiArena.Providers.Tests;

/// <summary>Captures requests and plays back canned responses: no network, no cost.</summary>
internal sealed class FakeHandler(params (HttpStatusCode Status, string Body)[] responses) : HttpMessageHandler
{
    private int _next;
    public List<(HttpRequestMessage Request, string Body)> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add((request, request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken)));
        var (status, body) = responses[Math.Min(_next++, responses.Length - 1)];
        var response = new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (status == HttpStatusCode.TooManyRequests)
            response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.Zero);
        response.Headers.Add("request-id", "req_test");
        return response;
    }

    public JsonElement LastJson => JsonDocument.Parse(Requests[^1].Body).RootElement;
}

// Tests that change API-key environment variables must not run at the same time.
[Collection("Environment")]
public class ProviderTests
{
    private static readonly ChatRequest Request = new("SYSTEM", ["history 1", "history 2"], "INSTRUCTION", 1000, AgentReply.JsonSchema);

    private static PricingCatalog Pricing()
    {
        var pricing = new PricingCatalog();
        pricing.Set("test-model", new ModelPricing(1m, 2m, 0.1m, 1.25m));
        return pricing;
    }

    [Fact]
    public async Task OpenAi_compatible_request_and_usage()
    {
        var handler = new FakeHandler((HttpStatusCode.OK, """
            {"model": "test-model-2026", "choices": [{"message": {"content": "{\"action\":\"wait\"}"}, "finish_reason": "stop"}],
             "usage": {"prompt_tokens": 1000, "completion_tokens": 100, "prompt_tokens_details": {"cached_tokens": 800}}}
            """));
        var model = new OpenAiCompatibleChatModel(new HttpClient(handler),
            new OpenAiCompatibleOptions("openai", "test-model", new Uri("https://api.example.com/v1"), "sk-test"), Pricing());

        var response = await model.CompleteAsync(Request, CancellationToken.None);

        var (request, _) = handler.Requests.Single();
        Assert.Equal("https://api.example.com/v1/chat/completions", request.RequestUri!.ToString());
        Assert.Equal("Bearer sk-test", request.Headers.Authorization!.ToString());
        var body = handler.LastJson;
        Assert.Equal("SYSTEM", body.GetProperty("messages")[0].GetProperty("content").GetString());
        Assert.Equal("history 1\n\nhistory 2\n\nINSTRUCTION", body.GetProperty("messages")[1].GetProperty("content").GetString());
        Assert.Equal(1000, body.GetProperty("max_completion_tokens").GetInt32());
        Assert.Equal("json_object", body.GetProperty("response_format").GetProperty("type").GetString());

        Assert.Equal("{\"action\":\"wait\"}", response.Text);
        Assert.Equal(new ModelUsage(200, 100, 800, 0, (200 * 1m + 100 * 2m + 800 * 0.1m) / 1_000_000m, 1), response.Usage);
    }

    [Fact]
    public async Task A_plain_text_request_does_not_ask_for_json_mode()
    {
        var handler = new FakeHandler((HttpStatusCode.OK, """
            {"choices": [{"message": {"content": "OK"}, "finish_reason": "stop"}], "usage": {"prompt_tokens": 10, "completion_tokens": 1}}
            """));
        var model = new OpenAiCompatibleChatModel(new HttpClient(handler),
            new OpenAiCompatibleOptions("deepseek", "test-model", new Uri("https://api.example.com"), "sk-test"), Pricing());

        await model.CompleteAsync(new ChatRequest("Answer with the single word OK.", [], "OK?", 64), CancellationToken.None);

        Assert.False(handler.LastJson.TryGetProperty("response_format", out _));
    }

    [Fact]
    public async Task Reasoning_blocks_are_skipped_and_only_the_answer_is_read()
    {
        var handler = new FakeHandler((HttpStatusCode.OK, """
            {"choices": [{"message": {"content": [
                {"type": "thinking", "thinking": [{"type": "text", "text": "I should wait. {\"action\":\"speak\"}"}]},
                {"type": "text", "text": "{\"action\":\"wait\"}"}]}, "finish_reason": "stop"}],
             "usage": {"prompt_tokens": 50, "completion_tokens": 58}}
            """));
        var model = new OpenAiCompatibleChatModel(new HttpClient(handler),
            new OpenAiCompatibleOptions("mistral", "test-model", new Uri("https://api.example.com/v1"), "k"), Pricing());

        var response = await model.CompleteAsync(Request, CancellationToken.None);

        Assert.Equal("{\"action\":\"wait\"}", response.Text);
    }

    [Fact]
    public async Task DeepSeek_cache_hits_are_read_too()
    {
        var handler = new FakeHandler((HttpStatusCode.OK, """
            {"choices": [{"message": {"content": "{}"}, "finish_reason": "stop"}],
             "usage": {"prompt_tokens": 1000, "completion_tokens": 10, "prompt_cache_hit_tokens": 600}}
            """));
        var model = new OpenAiCompatibleChatModel(new HttpClient(handler),
            new OpenAiCompatibleOptions("deepseek", "unknown-model", new Uri("https://api.example.com"), "k", "max_tokens"), Pricing());

        var response = await model.CompleteAsync(Request, CancellationToken.None);

        Assert.Equal(600, response.Usage.CacheReadTokens);
        Assert.Equal(400, response.Usage.InputTokens);
        Assert.False(response.Usage.IsPriced); // No price configured for this model.
        Assert.Equal(1000, handler.LastJson.GetProperty("max_tokens").GetInt32());
    }

    [Fact]
    public async Task Rate_limits_are_retried_and_other_errors_are_reported()
    {
        var ok = """{"choices": [{"message": {"content": "{}"}}], "usage": {}}""";
        var retried = new FakeHandler((HttpStatusCode.TooManyRequests, "{}"), (HttpStatusCode.OK, ok));
        var options = new OpenAiCompatibleOptions("openai", "test-model", new Uri("https://api.example.com/v1"), "k");

        await new OpenAiCompatibleChatModel(new HttpClient(retried), options, Pricing()).CompleteAsync(Request, CancellationToken.None);
        Assert.Equal(2, retried.Requests.Count);

        var failing = new FakeHandler((HttpStatusCode.BadRequest, """{"error": "bad model"}"""));
        var error = await Assert.ThrowsAsync<ProviderException>(() =>
            new OpenAiCompatibleChatModel(new HttpClient(failing), options, Pricing()).CompleteAsync(Request, CancellationToken.None));
        Assert.Equal(HttpStatusCode.BadRequest, error.Status);
        Assert.Contains("bad model", error.Message);
    }

    [Fact]
    public async Task Gemini_request_ignores_thoughts_and_bills_them_as_output()
    {
        var handler = new FakeHandler((HttpStatusCode.OK, """
            {"candidates": [{"content": {"parts": [{"text": "pondering", "thought": true}, {"text": "{\"action\":\"ready\"}"}]}, "finishReason": "STOP"}],
             "usageMetadata": {"promptTokenCount": 500, "candidatesTokenCount": 30, "thoughtsTokenCount": 70, "cachedContentTokenCount": 300},
             "modelVersion": "test-model"}
            """));
        var model = new GeminiChatModel(new HttpClient(handler), new GeminiOptions("test-model", "g-key"), Pricing());

        var response = await model.CompleteAsync(Request, CancellationToken.None);

        var (request, _) = handler.Requests.Single();
        Assert.EndsWith("/models/test-model:generateContent", request.RequestUri!.ToString());
        Assert.Equal("g-key", request.Headers.GetValues("x-goog-api-key").Single());
        var body = handler.LastJson;
        Assert.Equal("SYSTEM", body.GetProperty("systemInstruction").GetProperty("parts")[0].GetProperty("text").GetString());
        Assert.Equal(3, body.GetProperty("contents")[0].GetProperty("parts").GetArrayLength());
        Assert.Equal("application/json", body.GetProperty("generationConfig").GetProperty("responseMimeType").GetString());

        Assert.Equal("{\"action\":\"ready\"}", response.Text);
        Assert.Equal(200, response.Usage.InputTokens);
        Assert.Equal(300, response.Usage.CacheReadTokens);
        Assert.Equal(100, response.Usage.OutputTokens);
    }

    [Fact]
    public async Task Gemini_safety_block_is_a_refusal()
    {
        var handler = new FakeHandler((HttpStatusCode.OK, """{"candidates": [{"finishReason": "SAFETY"}], "usageMetadata": {}}"""));
        var response = await new GeminiChatModel(new HttpClient(handler), new GeminiOptions("m", "k"), Pricing())
            .CompleteAsync(Request, CancellationToken.None);
        Assert.Equal("refusal", response.StopReason);
    }

    [Fact]
    public async Task Anthropic_request_caches_the_prefix_and_constrains_the_output()
    {
        var handler = new FakeHandler((HttpStatusCode.OK, """
            {"id": "msg_1", "type": "message", "role": "assistant", "model": "claude-opus-5-5",
             "content": [{"type": "text", "text": "{\"action\":\"wait\"}"}],
             "stop_reason": "end_turn", "stop_sequence": null,
             "usage": {"input_tokens": 100, "output_tokens": 50, "cache_read_input_tokens": 2000, "cache_creation_input_tokens": 300}}
            """));
        var client = new AnthropicClient { ApiKey = "sk-ant-test", HttpClient = new HttpClient(handler), MaxRetries = 0 };
        var model = new AnthropicChatModel(client, new AnthropicOptions("claude-opus-5-5", Effort: "low"), PricingCatalog.CreateDefault());

        var response = await model.CompleteAsync(Request, CancellationToken.None);

        var body = handler.LastJson;
        Assert.Equal("ephemeral", body.GetProperty("system")[0].GetProperty("cache_control").GetProperty("type").GetString());
        var content = body.GetProperty("messages")[0].GetProperty("content");
        Assert.Equal(3, content.GetArrayLength());
        Assert.False(content[0].TryGetProperty("cache_control", out var none) && none.ValueKind != JsonValueKind.Null);
        Assert.Equal("ephemeral", content[1].GetProperty("cache_control").GetProperty("type").GetString());
        Assert.Equal("INSTRUCTION", content[2].GetProperty("text").GetString());
        Assert.Equal("json_schema", body.GetProperty("output_config").GetProperty("format").GetProperty("type").GetString());
        Assert.Equal("low", body.GetProperty("output_config").GetProperty("effort").GetString());
        Assert.Equal("default", body.GetProperty("fallbacks").GetString());
        Assert.Contains("server-side-fallback-2026-07-01", handler.Requests[0].Request.Headers.GetValues("anthropic-beta").Single());

        Assert.Equal("{\"action\":\"wait\"}", response.Text);
        Assert.Equal("end_turn", response.StopReason);
        Assert.Equal(new ModelUsage(100, 50, 2000, 300, (100 * 4m + 50 * 20m + 2000 * 0.20m + 300 * 5m) / 1_000_000m, 1), response.Usage);
    }

    [Fact]
    public void Factory_reads_specs_and_requires_keys()
    {
        var factory = new ChatModelFactory(new HttpClient(), PricingCatalog.CreateDefault());

        Assert.Throws<ArgumentException>(() => factory.Create("claude-opus-5-5"));
        Assert.Throws<ArgumentException>(() => factory.Create("acme:model"));

        var previous = Environment.GetEnvironmentVariable("DEEPSEEK_API_KEY");
        try
        {
            Environment.SetEnvironmentVariable("DEEPSEEK_API_KEY", null);
            var error = Assert.Throws<InvalidOperationException>(() => factory.Create("deepseek:some-model"));
            Assert.Contains("DEEPSEEK_API_KEY", error.Message);

            Environment.SetEnvironmentVariable("DEEPSEEK_API_KEY", "test");
            var model = factory.Create("deepseek:some-model@high");
            Assert.Equal(("deepseek", "some-model"), (model.Provider, model.Model));
        }
        finally
        {
            Environment.SetEnvironmentVariable("DEEPSEEK_API_KEY", previous);
        }
    }

    [Fact]
    public void Pricing_finds_dated_model_ids()
    {
        var pricing = PricingCatalog.CreateDefault();
        Assert.Equal(4m, pricing.Find("claude-opus-5-5")!.InputPerMTok);
        Assert.Equal(2m, pricing.Find("claude-sonnet-5-5-20261201")!.InputPerMTok);
        Assert.Null(pricing.Find("some-other-model"));
        Assert.Equal(0.15m, pricing.Find("mistral-small-2603")!.InputPerMTok);
        Assert.Equal(0.60m, pricing.Find("mistral-small-latest")!.OutputPerMTok);
    }

    [Fact]
    public void Mistral_needs_its_own_key()
    {
        var factory = new ChatModelFactory(new HttpClient(), PricingCatalog.CreateDefault());
        var previous = Environment.GetEnvironmentVariable("MISTRAL_API_KEY");
        try
        {
            Environment.SetEnvironmentVariable("MISTRAL_API_KEY", null);
            Assert.Contains("MISTRAL_API_KEY", Assert.Throws<InvalidOperationException>(() => factory.Create("mistral:mistral-small-latest")).Message);

            Environment.SetEnvironmentVariable("MISTRAL_API_KEY", "test");
            var model = factory.Create("mistral:mistral-small-latest");
            Assert.Equal(("mistral", "mistral-small-latest"), (model.Provider, model.Model));
        }
        finally
        {
            Environment.SetEnvironmentVariable("MISTRAL_API_KEY", previous);
        }
    }
}
