using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using AiArena.Core.Agents.Llm;

namespace AiArena.Providers;

/// <param name="MaxTokensField">"max_completion_tokens" for OpenAI, "max_tokens" for most compatible APIs.</param>
/// <param name="JsonMode">Sends response_format json_object. Disable for providers that reject it.</param>
/// <param name="ReasoningEffort">Optional "reasoning_effort" for reasoning models.</param>
public sealed record OpenAiCompatibleOptions(
    string Provider,
    string Model,
    Uri BaseUrl,
    string ApiKey,
    string MaxTokensField = "max_completion_tokens",
    bool JsonMode = true,
    string? ReasoningEffort = null);

/// <summary>
/// Chat Completions API: OpenAI and every compatible provider (DeepSeek, OpenRouter, Mistral,
/// Groq, Together, local servers...). These providers cache prompt prefixes automatically, so
/// the system prompt and history come first and stay byte-identical from call to call.
/// </summary>
public sealed class OpenAiCompatibleChatModel(HttpClient http, OpenAiCompatibleOptions options, PricingCatalog pricing) : IChatModel
{
    public string Provider => options.Provider;
    public string Model => options.Model;

    public async Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken cancellationToken)
    {
        var user = string.Join("\n\n", request.Context.Append(request.Instruction));
        var body = new JsonObject
        {
            ["model"] = options.Model,
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "system", ["content"] = request.System },
                new JsonObject { ["role"] = "user", ["content"] = user },
            },
            [options.MaxTokensField] = request.MaxOutputTokens,
        };
        // Only for requests that expect a JSON reply: some providers (DeepSeek) refuse JSON mode
        // when the prompt never says "json", e.g. the plain availability check at match launch.
        if (options.JsonMode && request.JsonSchema is not null)
            body["response_format"] = new JsonObject { ["type"] = "json_object" };
        if (options.ReasoningEffort is { } effort)
            body["reasoning_effort"] = effort;

        var url = new Uri(options.BaseUrl.ToString().TrimEnd('/') + "/chat/completions");
        using var document = await HttpJson.PostAsync(http, url, body,
            h => h.Authorization = new AuthenticationHeaderValue("Bearer", options.ApiKey), options.Provider, cancellationToken);

        var root = document.RootElement;
        var choice = root.GetProperty("choices")[0];
        var text = Content(choice.GetProperty("message"));
        var finish = HttpJson.String(choice, "finish_reason");

        var usage = root.TryGetProperty("usage", out var u) ? u : default;
        var prompt = HttpJson.Long(usage, "prompt_tokens");
        // OpenAI reports cached tokens in prompt_tokens_details, DeepSeek in prompt_cache_hit_tokens.
        var cached = Math.Max(HttpJson.Long(usage, "prompt_tokens_details", "cached_tokens"), HttpJson.Long(usage, "prompt_cache_hit_tokens"));
        var output = HttpJson.Long(usage, "completion_tokens");
        var model = HttpJson.String(root, "model") ?? options.Model;

        return new ChatResponse(text, pricing.Usage(pricing.PriceKey(options.Model, model), prompt - cached, output, cached, 0), model,
            finish == "content_filter" ? "refusal" : finish);
    }

    /// <summary>
    /// The answer's text. Reasoning models (Mistral's, for one) send a list of blocks instead of a
    /// string: their reasoning ("thinking"), then the answer ("text"). Only the text blocks are kept.
    /// </summary>
    private static string Content(JsonElement message)
    {
        if (!message.TryGetProperty("content", out var content))
            return "";
        if (content.ValueKind == JsonValueKind.String)
            return content.GetString() ?? "";
        if (content.ValueKind != JsonValueKind.Array)
            return "";
        return string.Concat(content.EnumerateArray()
            .Where(block => HttpJson.String(block, "type") == "text")
            .Select(block => HttpJson.String(block, "text")));
    }
}
