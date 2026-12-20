using System.Net;
using AiArena.Providers;

namespace AiArena.Providers.Tests;

/// <summary>Answers by host name, for calls to several services.</summary>
internal sealed class RoutingHandler(Dictionary<string, string> bodies) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(bodies[request.RequestUri!.Host]) });
}

[Collection("Environment")]
public class ModelListerTests
{
    private static async Task<T> WithKey<T>(string variable, Func<Task<T>> run)
    {
        var previous = Environment.GetEnvironmentVariable(variable);
        Environment.SetEnvironmentVariable(variable, "test");
        try { return await run(); }
        finally { Environment.SetEnvironmentVariable(variable, previous); }
    }

    [Fact]
    public async Task Mistral_lists_chat_models_with_known_prices_and_caches_them()
    {
        var handler = new FakeHandler((HttpStatusCode.OK, """
            {"data":[
              {"id":"mistral-small-latest","capabilities":{"completion_chat":true}},
              {"id":"mistral-embed","capabilities":{"completion_chat":false}},
              {"id":"magistral-medium-latest","capabilities":{"completion_chat":true}}]}
            """));
        var lister = new ModelLister(new HttpClient(handler), PricingCatalog.CreateDefault());

        var models = await WithKey("MISTRAL_API_KEY", () => lister.ListAsync("mistral"));

        Assert.Equal(["magistral-medium-latest", "mistral-small-latest"], models.Select(m => m.Id));
        Assert.Equal("mistral:mistral-small-latest", models[1].Spec);
        Assert.Equal((0.15m, 0.60m), (models[1].InputPerMTok, models[1].OutputPerMTok));
        Assert.Null(models[0].InputPerMTok);
        Assert.Equal("Bearer test", handler.Requests[0].Request.Headers.Authorization!.ToString());

        await WithKey("MISTRAL_API_KEY", () => lister.ListAsync("mistral"));
        Assert.Single(handler.Requests, r => r.Request.RequestUri!.Host == "api.mistral.ai");
    }

    [Fact]
    public async Task Missing_prices_are_found_at_openrouter_under_the_model_names()
    {
        var handler = new RoutingHandler(new()
        {
            ["api.mistral.ai"] = """
                {"data":[
                  {"id":"mistral-small-latest","name":"mistral-small-2603","aliases":["mistral-small-2603"],"capabilities":{"completion_chat":true}},
                  {"id":"mistral-large-2512","name":"mistral-large-2512","capabilities":{"completion_chat":true}},
                  {"id":"mystery-model","capabilities":{"completion_chat":true}}]}
                """,
            ["openrouter.ai"] = """
                {"data":[
                  {"id":"mistralai/mistral-small-2603","pricing":{"prompt":"0.00000015","completion":"0.0000006"}},
                  {"id":"mistralai/mistral-small-2603:batch","pricing":{"prompt":"0.000000075","completion":"0.0000003"}},
                  {"id":"mistralai/mistral-large-2512","pricing":{"prompt":"0.0000005","completion":"0.0000015"}},
                  {"id":"google/mystery-model","pricing":{"prompt":"0.000009","completion":"0.000009"}}]}
                """,
        });
        // The catalog only knows the "mistral-large" family, at another price.
        var lister = new ModelLister(new HttpClient(handler), PricingCatalog.CreateDefault());

        var models = (await WithKey("MISTRAL_API_KEY", () => lister.ListAsync("mistral"))).ToDictionary(m => m.Id);

        Assert.Equal((0.15m, 0.6m, "openrouter"), (models["mistral-small-latest"].InputPerMTok, models["mistral-small-latest"].OutputPerMTok, models["mistral-small-latest"].PriceSource));
        Assert.Equal((0.5m, "openrouter"), (models["mistral-large-2512"].InputPerMTok, models["mistral-large-2512"].PriceSource));
        // Another vendor's model of the same name is not taken.
        Assert.Null(models["mystery-model"].InputPerMTok);
    }

    [Fact]
    public void A_call_answered_under_another_name_keeps_the_requested_price()
    {
        var pricing = new PricingCatalog();
        pricing.Set("mistral-small-latest", new AiArena.Core.Agents.ModelPricing(0.15m, 0.6m));
        Assert.Equal("mistral-small-latest", pricing.PriceKey("mistral-small-latest", "mistral-small-2603"));
        pricing.Set("mistral-small-2603", new AiArena.Core.Agents.ModelPricing(0.2m, 0.8m));
        Assert.Equal("mistral-small-latest", pricing.PriceKey("mistral-small-latest", "mistral-small-2603"));

        var family = PricingCatalog.CreateDefault();
        Assert.Equal("claude-sonnet-5-5-20261201", family.PriceKey("claude-sonnet-5-5-x", "claude-sonnet-5-5-20261201"));
    }

    [Fact]
    public async Task OpenRouter_prices_per_token_become_prices_per_million()
    {
        var handler = new FakeHandler((HttpStatusCode.OK, """
            {"data":[{"id":"vendor/model","pricing":{"prompt":"0.0000002","completion":"0.0000006"}}]}
            """));
        var lister = new ModelLister(new HttpClient(handler), new PricingCatalog());

        var model = Assert.Single(await WithKey("OPENROUTER_API_KEY", () => lister.ListAsync("openrouter")));

        Assert.Equal(("openrouter:vendor/model", 0.2m, 0.6m), (model.Spec, model.InputPerMTok, model.OutputPerMTok));
    }

    [Fact]
    public async Task Gemini_keeps_models_that_generate_content()
    {
        var handler = new FakeHandler((HttpStatusCode.OK, """
            {"models":[
              {"name":"models/gemini-3.1-flash-lite","supportedGenerationMethods":["generateContent","countTokens"]},
              {"name":"models/text-embedding-005","supportedGenerationMethods":["embedContent"]}]}
            """));
        var lister = new ModelLister(new HttpClient(handler), PricingCatalog.CreateDefault());

        var model = Assert.Single(await WithKey("GEMINI_API_KEY", () => lister.ListAsync("gemini")));

        Assert.Equal(("gemini:gemini-3.1-flash-lite", 0.25m), (model.Spec, model.InputPerMTok));
    }

    [Fact]
    public async Task Listing_needs_the_provider_key()
    {
        var previous = Environment.GetEnvironmentVariable("DEEPSEEK_API_KEY");
        Environment.SetEnvironmentVariable("DEEPSEEK_API_KEY", null);
        try
        {
            var lister = new ModelLister(new HttpClient(new FakeHandler((HttpStatusCode.OK, "{}"))), new PricingCatalog());
            await Assert.ThrowsAsync<InvalidOperationException>(() => lister.ListAsync("deepseek"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("DEEPSEEK_API_KEY", previous);
        }
    }
}