using System.Text.Json;
using AiArena.Core.Agents.Llm;
using Anthropic;
using Anthropic.Models.Beta.Messages;

namespace AiArena.Providers;

/// <param name="Effort">Optional output_config.effort: low, medium, high, xhigh, max.</param>
/// <param name="StructuredOutput">Constrains the reply to the agent JSON schema.</param>
/// <param name="RefusalFallback">On models that support it, a refused request is re-served by the fallback model Anthropic recommends.</param>
public sealed record AnthropicOptions(
    string Model,
    string? Effort = null,
    bool StructuredOutput = true,
    bool RefusalFallback = true);

/// <summary>
/// Claude through the official Anthropic SDK. Prompt caching: the system prompt and the last
/// history segment carry cache breakpoints, so each call re-reads the previous call's prefix
/// from cache instead of paying full input price for the whole game history.
/// </summary>
public sealed class AnthropicChatModel(AnthropicClient client, AnthropicOptions options, PricingCatalog pricing) : IChatModel
{
    private const string FallbackBeta = "server-side-fallback-2026-07-01";

    private static readonly string[] FallbackModels =
        ["claude-fable-5-2", "claude-fable-5-1", "claude-opus-5-5", "claude-opus-5", "claude-sonnet-5-5"];

    public string Provider => "anthropic";
    public string Model => options.Model;

    public async Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken cancellationToken)
    {
        var content = new List<BetaContentBlockParam>();
        for (var i = 0; i < request.Context.Count; i++)
        {
            content.Add(new BetaTextBlockParam
            {
                Text = request.Context[i],
                CacheControl = i == request.Context.Count - 1 ? new BetaCacheControlEphemeral() : null,
            });
        }
        content.Add(new BetaTextBlockParam { Text = request.Instruction });

        var parameters = new MessageCreateParams
        {
            Model = options.Model,
            MaxTokens = request.MaxOutputTokens,
            System = new List<BetaTextBlockParam>
            {
                new() { Text = request.System, CacheControl = new BetaCacheControlEphemeral() },
            },
            Messages = [new BetaUserMessageParam { Content = content }],
            OutputConfig = BuildOutputConfig(request),
        };

        if (options.RefusalFallback && FallbackModels.Contains(options.Model))
        {
            parameters = parameters with
            {
                Betas = [FallbackBeta],
                Fallbacks = new Default(),
            };
        }

        var message = await client.Beta.Messages.Create(parameters, cancellationToken);

        var text = string.Concat(message.Content.Select(b => b.Value).OfType<BetaTextBlock>().Select(b => b.Text));
        var usage = message.Usage;
        var model = Unquote(message.Model.ToString());
        return new ChatResponse(
            text,
            pricing.Usage(model, usage.InputTokens, usage.OutputTokens, usage.CacheReadInputTokens ?? 0, usage.CacheCreationInputTokens ?? 0),
            model,
            message.StopReason is { } stop ? Unquote(stop.ToString()) : null);
    }

    /// <summary>The SDK's enum wrappers render as JSON values ("end_turn" with its quotes).</summary>
    private static string Unquote(string value) => value.Trim('"');

    private BetaOutputConfig? BuildOutputConfig(ChatRequest request)
    {
        if (!options.StructuredOutput && options.Effort is null)
            return null;

        var config = new BetaOutputConfig();
        if (options.StructuredOutput && request.JsonSchema is { } schema)
        {
            config = config with
            {
                Format = new BetaJsonOutputFormat
                {
                    Schema = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(schema)!,
                },
            };
        }
        if (options.Effort is { } effort)
            config = config with { Effort = Enum.Parse<Effort>(effort, ignoreCase: true) };
        return config;
    }
}
