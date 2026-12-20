namespace AiArena.Core.Agents.Llm;

/// <summary>
/// Provider-neutral request. The prompt is split for prompt caching: <see cref="System"/> never
/// changes during a match, <see cref="Context"/> only grows by appending segments (one per game
/// phase), and <see cref="Instruction"/>, the only volatile part, comes last.
/// </summary>
public sealed record ChatRequest(
    string System,
    IReadOnlyList<string> Context,
    string Instruction,
    int MaxOutputTokens,
    string? JsonSchema = null);

public sealed record ChatResponse(string Text, ModelUsage Usage, string Model, string? StopReason = null);

/// <summary>One model of one provider. Implementations live in AiArena.Providers.</summary>
public interface IChatModel
{
    string Provider { get; }

    string Model { get; }

    Task<ChatResponse> CompleteAsync(ChatRequest request, CancellationToken cancellationToken);
}
