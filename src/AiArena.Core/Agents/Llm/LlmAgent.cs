using AiArena.Core.Games;

namespace AiArena.Core.Agents.Llm;

/// <summary>
/// Game-specific prompt writing. The agent stays generic: it only applies the memory policy,
/// calls the model and parses the reply.
/// </summary>
public interface IGamePrompter
{
    string GameType { get; }

    /// <summary>Rules, identity, role, personality and output format. Must not change during a match.</summary>
    string BuildSystemPrompt(DecisionContext context, AgentProfile profile);

    /// <summary>History rendered as append-only segments (e.g. one per phase), to keep cache prefixes stable.</summary>
    IReadOnlyList<string> RenderHistory(DecisionContext context, IReadOnlyList<GameEvent> events);

    /// <summary>The current situation and the decision to take.</summary>
    string BuildInstruction(DecisionContext context, AgentProfile profile);

    /// <summary>Turns a player reference written by a model ("Alice", "#3", "3") into a seat.</summary>
    int? ResolvePlayer(GameConfiguration configuration, string reference);
}

/// <summary>An agent played by a language model.</summary>
public sealed class LlmAgent : IAgent
{
    private readonly IChatModel _model;
    private readonly IGamePrompter _prompter;
    private readonly AgentProfile _profile;

    public LlmAgent(IChatModel model, IGamePrompter prompter, AgentProfile? profile = null, string? name = null)
    {
        _model = model;
        _prompter = prompter;
        _profile = profile ?? new AgentProfile();
        Descriptor = new AgentDescriptor(
            name ?? model.Model, model.Provider, model.Model, _profile.Personality, _profile.MemoryPolicy.ToString(), _profile.Language);
    }

    public AgentDescriptor Descriptor { get; }

    public async Task<AgentDecision> DecideAsync(DecisionContext context, CancellationToken cancellationToken)
    {
        var request = new ChatRequest(
            _prompter.BuildSystemPrompt(context, _profile),
            _prompter.RenderHistory(context, _profile.MemoryPolicy.Apply(context.VisibleEvents)),
            _prompter.BuildInstruction(context, _profile),
            _profile.MaxOutputTokens,
            AgentReply.JsonSchema);

        var response = await _model.CompleteAsync(request, cancellationToken);

        if (string.Equals(response.StopReason, "refusal", StringComparison.OrdinalIgnoreCase))
            throw new AgentException("The model refused to answer.", response.Usage);

        AgentReply reply;
        try
        {
            reply = AgentReply.Parse(response.Text, r => _prompter.ResolvePlayer(context.Configuration, r));
        }
        catch (FormatException ex)
        {
            var truncated = response.StopReason?.ToLowerInvariant() is "max_tokens" or "maxtokens" or "length"
                ? " (reply truncated by the token limit)"
                : "";
            throw new AgentException($"Unusable reply{truncated}: {ex.Message}", response.Usage, ex);
        }

        var action = new GameAction(context.Player, reply.Action, reply.Target, reply.Text, reply.Amount, reply.Involvement, reply.Interest,
            reply.Mentions);
        return new AgentDecision(action, reply.Thought, response.Usage);
    }
}
