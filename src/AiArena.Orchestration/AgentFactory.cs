using AiArena.Core.Agents;
using AiArena.Core.Agents.Llm;
using AiArena.Core.Games;
using AiArena.Core.Randomness;
using AiArena.Games;
using AiArena.Providers;

namespace AiArena.Orchestration;

public interface IAgentFactory
{
    IAgent Create(SeatPlan seat, int index, GameConfiguration configuration);
}

/// <summary>Random agents for "random" seats, LLM agents for provider:model seats.</summary>
public sealed class AgentFactory(ChatModelFactory models) : IAgentFactory
{
    public IAgent Create(SeatPlan seat, int index, GameConfiguration configuration)
    {
        if (seat.Model.Equals("random", StringComparison.OrdinalIgnoreCase))
            return new RandomAgent(DeterministicRandom.Derive(configuration.Seed, (ulong)index + 1), $"Sim-{index}");

        var profile = new AgentProfile(seat.Language, seat.Personality, MemoryPolicy.Parse(seat.Memory));
        return new LlmAgent(models.Create(seat.Model), GameCatalog.CreatePrompter(configuration.GameType), profile);
    }
}

public static class RosterValidator
{
    /// <summary>
    /// Refuses unpriced models unless allowed: their spending could not be capped. Also
    /// checks each spec builds a model, so a missing API key fails at startup and not mid-match.
    /// </summary>
    public static void Validate(ArenaSettings settings, PricingCatalog pricing, ChatModelFactory? models)
    {
        foreach (var entry in settings.Roster.Where(r => r.Enabled && !r.IsSimulated))
        {
            if (!settings.Budget.AllowUnpricedModels && pricing.Find(RosterEntry.ModelId(entry.Model)) is null)
                throw new InvalidOperationException(
                    $"No price is known for '{entry.Model}', so its spending cannot be capped. " +
                    "Add it to the pricing file, or set Arena:Budget:AllowUnpricedModels.");
            models?.Create(entry.Model);
        }
    }
}
