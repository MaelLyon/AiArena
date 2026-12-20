using AiArena.Core.Games;
using AiArena.Core.Randomness;

namespace AiArena.Orchestration;

/// <param name="Model">"random" or provider:model[@effort].</param>
public sealed record SeatPlan(string Model, string Personality, string Memory, string Language);

/// <summary>
/// Choices an administrator makes for one match; whatever is left null is drawn as usual.
/// </summary>
/// <param name="Players">Number of players.</param>
/// <param name="Seats">A model spec per seat, or null to draw that seat from the roster. Needs <paramref name="Players"/>.</param>
/// <param name="Options">Game options replacing the configured ones for this match.</param>
/// <param name="MaxCostUsd">Cost ceiling of this match, in place of Arena:Budget:MaxPerMatchUsd.</param>
/// <param name="Language">Language the players write in, in place of one drawn from Arena:Languages.</param>
public sealed record MatchSetup(
    int? Players = null, IReadOnlyList<string?>? Seats = null, IReadOnlyDictionary<string, string>? Options = null, decimal? MaxCostUsd = null,
    string? Language = null);

/// <summary>Everything needed to start a match, decided before it runs.</summary>
/// <param name="MaxCostUsd">This match's own cost ceiling; null for the configured one.</param>
public sealed record MatchPlan(GameConfiguration Configuration, IReadOnlyList<SeatPlan> Seats, bool Ranked, decimal? MaxCostUsd = null);

/// <summary>
/// Draws match configurations from the settings: player count, a model per seat (weighted,
/// with repetition), and for casual matches a personality and memory per seat. The draw
/// depends only on the settings, the schedule seed and the match number.
/// </summary>
public sealed class LineupGenerator(ArenaSettings settings, GameRegistry registry)
{
    public MatchPlan Create(ulong scheduleSeed, long matchNumber, MatchSetup? setup = null)
    {
        var random = new DeterministicRandom(DeterministicRandom.Derive(scheduleSeed, (ulong)matchNumber));
        var definition = registry.Get(settings.GameType);

        var min = Math.Max(settings.MinPlayers, definition.MinPlayers);
        var max = Math.Min(settings.MaxPlayers, definition.MaxPlayers);
        if (min > max)
            throw new InvalidOperationException(
                $"{definition.DisplayName} needs {definition.MinPlayers} to {definition.MaxPlayers} players.");

        // Drawn even when chosen, so the rest of the draw stays the same.
        var drawnPlayers = random.NextInt(min, max + 1);
        var players = setup?.Players ?? drawnPlayers;
        var ranked = random.NextDouble() < settings.RankedShare;
        var drawnLanguage = random.Pick(settings.EffectiveLanguages);
        var language = setup?.Language?.Trim().ToLowerInvariant() is { Length: > 0 } chosenLanguage ? chosenLanguage : drawnLanguage;
        var roster = settings.Roster.Where(r => r.Enabled && r.Weight > 0).ToList();

        var seats = Enumerable.Range(0, players).Select(i => new SeatPlan(
            PickWeighted(random, roster) is var drawn && setup?.Seats is { } chosen && i < chosen.Count && chosen[i] is { } model
                ? model
                : drawn.Model,
            ranked ? "neutral" : random.Pick(settings.EffectivePersonalities),
            ranked ? "full" : random.Pick(settings.EffectiveMemoryModes),
            language)).ToList();

        var options = new Dictionary<string, string>(settings.GameOptions);
        foreach (var (key, value) in setup?.Options ?? new Dictionary<string, string>())
            options[key] = value;
        var configuration = new GameConfiguration(definition.GameType, players, random.NextULong(), options);
        return new MatchPlan(configuration, seats, ranked, setup?.MaxCostUsd);
    }

    private static RosterEntry PickWeighted(DeterministicRandom random, IReadOnlyList<RosterEntry> roster)
    {
        var roll = random.NextDouble() * roster.Sum(r => r.Weight);
        foreach (var entry in roster)
        {
            roll -= entry.Weight;
            if (roll < 0)
                return entry;
        }
        return roster[^1];
    }
}
