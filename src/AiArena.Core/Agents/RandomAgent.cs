using AiArena.Core.Games;
using AiArena.Core.Randomness;

namespace AiArena.Core.Agents;

/// <summary>
/// Simulated agent: picks a random allowed move, a random valid target, an optional random
/// amount and a canned line. Used to test engines and the orchestration without any API call
/// or cost.
/// </summary>
public sealed class RandomAgent(ulong seed, string name = "Random") : IAgent
{
    private static readonly string[] Lines =
    [
        "Je n'ai rien remarqué de suspect pour l'instant.",
        "Le comportement de certains me paraît étrange.",
        "Je préfère écouter avant d'accuser quelqu'un.",
        "Je fais confiance au village sur ce coup-là.",
        "Quelqu'un ici ment, j'en suis certain.",
        "Votons avec prudence, une erreur nous coûterait cher.",
        "Non !",
        "Pourquoi tu dis ça ?",
    ];

    private readonly DeterministicRandom _random = new(seed);

    public AgentDescriptor Descriptor { get; } = new(name, "Simulated", "random-v3");

    public Task<AgentDecision> DecideAsync(DecisionContext context, CancellationToken cancellationToken)
    {
        var option = _random.Pick(context.Request.Options);
        int? target = option.RequiresTarget ? _random.Pick(option.ValidTargets) : null;
        int? amount = option.Amount is { } range && _random.NextInt(2) == 0
            ? range.Min + _random.NextInt(range.Max - range.Min + 1)
            : null;
        var speaks = option.Text switch
        {
            TextRequirement.Required => true,
            TextRequirement.Optional => _random.NextInt(2) == 0,
            _ => false,
        };
        var action = new GameAction(context.Player, option.Kind, target, speaks ? _random.Pick(Lines) : null, amount,
            Math.Round(_random.NextDouble(), 2));
        return Task.FromResult(new AgentDecision(action));
    }
}
