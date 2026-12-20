using AiArena.Core.Agents.Llm;
using Anthropic;

namespace AiArena.Providers;

/// <summary>
/// Builds a model from a "provider:model" spec, e.g. "anthropic:claude-haiku-5-5",
/// "openai:&lt;model&gt;", "gemini:&lt;model&gt;", "deepseek:&lt;model&gt;", "mistral:&lt;model&gt;", "openrouter:&lt;vendor/model&gt;",
/// "xai:&lt;model&gt;" (Grok), "meta:&lt;model&gt;" (Llama API), "alibaba:&lt;model&gt;" (Qwen, Model Studio) and
/// "microsoft:&lt;deployment&gt;" (a model deployed on the Azure AI Foundry resource of AZURE_AI_ENDPOINT).
/// An optional "@effort" suffix sets the reasoning effort where the provider supports it.
/// API keys come from environment variables, never from the spec.
/// </summary>
public sealed class ChatModelFactory(HttpClient http, PricingCatalog pricing)
{
    public static IReadOnlyList<string> Providers { get; } =
        ["anthropic", "openai", "gemini", "deepseek", "mistral", "xai", "meta", "alibaba", "microsoft", "openrouter"];

    public const string XaiUrl = "https://api.x.ai/v1";
    public const string MetaUrl = "https://api.llama.com/compat/v1";
    /// <summary>Model Studio, international (Singapore) region; ALIBABA_BASE_URL picks another region.</summary>
    public const string AlibabaUrl = "https://dashscope-intl.aliyuncs.com/compatible-mode/v1";

    /// <summary>Base URL of a provider whose address depends on the account, from the environment.</summary>
    public static string? AlibabaBaseUrl => Environment.GetEnvironmentVariable("ALIBABA_BASE_URL") is { Length: > 0 } url ? url : AlibabaUrl;

    /// <summary>The Foundry resource's OpenAI v1 address: https://&lt;resource&gt;.services.ai.azure.com/openai/v1.</summary>
    public static string? MicrosoftBaseUrl => Environment.GetEnvironmentVariable("AZURE_AI_ENDPOINT") is { Length: > 0 } url
        ? url.TrimEnd('/') is var trimmed && trimmed.EndsWith("/openai/v1", StringComparison.OrdinalIgnoreCase) ? trimmed : trimmed + "/openai/v1"
        : null;

    /// <summary>Environment variables holding each provider's API key (any one is enough).</summary>
    public static IReadOnlyDictionary<string, string[]> KeyVariables { get; } = new Dictionary<string, string[]>
    {
        ["anthropic"] = ["ANTHROPIC_API_KEY", "ANTHROPIC_AUTH_TOKEN"],
        ["openai"] = ["OPENAI_API_KEY"],
        ["gemini"] = ["GEMINI_API_KEY", "GOOGLE_API_KEY"],
        ["deepseek"] = ["DEEPSEEK_API_KEY"],
        ["mistral"] = ["MISTRAL_API_KEY"],
        ["xai"] = ["XAI_API_KEY"],
        ["meta"] = ["LLAMA_API_KEY"],
        ["alibaba"] = ["DASHSCOPE_API_KEY"],
        ["microsoft"] = ["AZURE_AI_API_KEY"],
        ["openrouter"] = ["OPENROUTER_API_KEY"],
    };

    /// <summary>True when an API key for the provider is set in the environment.</summary>
    public static bool HasKey(string provider) =>
        KeyVariables.TryGetValue(provider, out var variables)
        && variables.Any(v => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(v)))
        // Microsoft also needs the address of the Foundry resource.
        && (provider != "microsoft" || MicrosoftBaseUrl is not null);

    public IChatModel Create(string spec)
    {
        var separator = spec.IndexOf(':');
        if (separator <= 0 || separator == spec.Length - 1)
            throw new ArgumentException($"Model spec '{spec}' must look like provider:model.");

        var provider = spec[..separator].Trim().ToLowerInvariant();
        var model = spec[(separator + 1)..].Trim();
        string? effort = null;
        if (model.LastIndexOf('@') is var at and > 0)
        {
            effort = model[(at + 1)..];
            model = model[..at];
        }

        return provider switch
        {
            "anthropic" => new AnthropicChatModel(CreateAnthropicClient(), new AnthropicOptions(model, effort), pricing),
            "openai" => Compatible("openai", model, "https://api.openai.com/v1", "OPENAI_API_KEY", "max_completion_tokens", true, effort),
            "deepseek" => Compatible("deepseek", model, "https://api.deepseek.com", "DEEPSEEK_API_KEY", "max_tokens", true, effort),
            "mistral" => Compatible("mistral", model, "https://api.mistral.ai/v1", "MISTRAL_API_KEY", "max_tokens", true, effort),
            "openrouter" => Compatible("openrouter", model, "https://openrouter.ai/api/v1", "OPENROUTER_API_KEY", "max_tokens", false, effort),
            "xai" => Compatible("xai", model, XaiUrl, "XAI_API_KEY", "max_tokens", true, effort),
            // The Llama API's OpenAI-compatible routes; JSON is asked for in the prompt only.
            "meta" => Compatible("meta", model, MetaUrl, "LLAMA_API_KEY", "max_completion_tokens", false, effort),
            "alibaba" => Compatible("alibaba", model, AlibabaBaseUrl!, "DASHSCOPE_API_KEY", "max_tokens", true, effort),
            // Foundry serves models of many vendors: not all accept response_format.
            "microsoft" => Compatible("microsoft", model,
                MicrosoftBaseUrl ?? throw new InvalidOperationException("Missing AZURE_AI_ENDPOINT (https://<resource>.services.ai.azure.com)."),
                "AZURE_AI_API_KEY", "max_completion_tokens", false, effort),
            "gemini" => new GeminiChatModel(http, new GeminiOptions(model, Key("GEMINI_API_KEY", "GOOGLE_API_KEY")), pricing),
            _ => throw new ArgumentException($"Unknown provider '{provider}'. Known: {string.Join(", ", Providers)}."),
        };
    }

    private OpenAiCompatibleChatModel Compatible(
        string provider, string model, string baseUrl, string keyVariable, string maxTokensField, bool jsonMode, string? effort) =>
        new(http, new OpenAiCompatibleOptions(provider, model, new Uri(baseUrl), Key(keyVariable), maxTokensField, jsonMode, effort), pricing);

    /// <summary>
    /// The SDK resolves credentials itself: ANTHROPIC_API_KEY, ANTHROPIC_AUTH_TOKEN or an
    /// `ant auth login` profile.
    /// </summary>
    private static AnthropicClient CreateAnthropicClient() => new();

    private static string Key(params string[] variables) =>
        variables.Select(Environment.GetEnvironmentVariable).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))
        ?? throw new InvalidOperationException($"Missing API key: set {string.Join(" or ", variables)}.");
}
