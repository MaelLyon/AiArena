using AiArena.Core.Games;

namespace AiArena.Core.Agents.Llm;

public enum MemoryMode
{
    /// <summary>Every event the player has seen since the start.</summary>
    Full,

    /// <summary>Only the last <see cref="MemoryPolicy.WindowSize"/> events.</summary>
    Window,

    /// <summary>Only the events of the current round (night + day).</summary>
    CurrentRound,
}

/// <summary>
/// How much history the agent is given. Private facts the game keeps for the player (role,
/// teammates, seer findings...) stay available in every mode.
/// </summary>
public sealed record MemoryPolicy(MemoryMode Mode = MemoryMode.Full, int WindowSize = 40)
{
    public static readonly MemoryPolicy Full = new();

    public IReadOnlyList<GameEvent> Apply(IReadOnlyList<GameEvent> events) => Mode switch
    {
        MemoryMode.Window => events.Skip(Math.Max(0, events.Count - WindowSize)).ToList(),
        MemoryMode.CurrentRound when events.Count > 0 => events.Where(e => e.Round == events[^1].Round).ToList(),
        _ => events,
    };

    /// <summary>Parses "full", "none" (current round only) or "window:N".</summary>
    public static MemoryPolicy Parse(string value)
    {
        var parts = value.Split(':', 2);
        return parts[0].Trim().ToLowerInvariant() switch
        {
            "full" => Full,
            "none" or "round" => new MemoryPolicy(MemoryMode.CurrentRound),
            "window" or "limited" => new MemoryPolicy(MemoryMode.Window, parts.Length > 1 ? int.Parse(parts[1]) : 40),
            _ => throw new ArgumentException($"Unknown memory mode '{value}'. Use full, none or window:N."),
        };
    }

    public override string ToString() => Mode switch
    {
        MemoryMode.Window => $"window:{WindowSize}",
        MemoryMode.CurrentRound => "none",
        _ => "full",
    };
}

public static class Personalities
{
    private static readonly Dictionary<string, string> Catalog = new(StringComparer.OrdinalIgnoreCase)
    {
        ["neutral"] = "Play naturally and rationally, like an experienced player.",
        ["aggressive"] = "You are bold and confrontational: you accuse quickly, press others with questions and push hard for the vote you want.",
        ["cautious"] = "You are careful and measured: you observe before speaking, avoid early accusations and only change your mind on evidence.",
        ["deceptive"] = "You are a skilled manipulator: you use misdirection, plant doubts and build convenient alliances whenever it serves your team.",
        ["talkative"] = "You are chatty and expressive: you react to most messages and think out loud.",
        ["quiet"] = "You speak rarely and briefly; when you do, every word counts.",
    };

    public static IReadOnlyCollection<string> Known => Catalog.Keys;

    /// <summary>How readily a personality speaks up, 0 to 1, for games where one player speaks at a time.</summary>
    public static double Sensitivity(string? personality) => personality?.ToLowerInvariant() switch
    {
        "talkative" => 0.7,
        "aggressive" => 0.65,
        "cautious" => 0.4,
        "quiet" => 0.3,
        _ => 0.5,
    };

    /// <summary>Description of a known personality, or the value itself as a custom description.</summary>
    public static string Describe(string personality) =>
        Catalog.TryGetValue(personality, out var description) ? description : personality;
}

/// <summary>How an LLM agent plays, independently of the model behind it.</summary>
public sealed record AgentProfile(
    string Language = "fr",
    string Personality = "neutral",
    MemoryPolicy? Memory = null,
    int MaxOutputTokens = 16_000)
{
    public MemoryPolicy MemoryPolicy => Memory ?? MemoryPolicy.Full;

    /// <summary>Languages the players can be told to write in, by code.</summary>
    public static IReadOnlyList<string> KnownLanguages { get; } = ["fr", "en", "es", "de", "it", "pt"];

    public string LanguageName => Language.ToLowerInvariant() switch
    {
        "fr" => "French",
        "en" => "English",
        "es" => "Spanish",
        "de" => "German",
        "it" => "Italian",
        "pt" => "Portuguese",
        _ => Language,
    };
}
