using System.Globalization;
using System.Text.Json;
using AiArena.Core.Games;

namespace AiArena.Core.Agents.Llm;

/// <summary>
/// The JSON object every model must answer with, and its tolerant parser: models wrap JSON
/// in code fences, add prose around it, quote numbers or name players instead of giving seats.
/// </summary>
public sealed record AgentReply(string Action, int? Target, string? Text, int? Amount, string? Thought, double? Involvement = null,
    IReadOnlyList<PlayerInterest>? Interest = null, IReadOnlyList<PlayerMention>? Mentions = null)
{
    /// <summary>JSON schema for providers that support constrained output.</summary>
    public const string JsonSchema = """
        {
          "type": "object",
          "properties": {
            "thought": { "type": "string", "description": "Private reasoning, one or two sentences." },
            "action": { "type": "string" },
            "target": { "type": "integer" },
            "text": { "type": "string" },
            "amount": { "type": "integer" },
            "involvement": { "type": "number", "description": "How much you want to take part right now, 0 to 1." },
            "interest": {
              "type": "array",
              "description": "Players you want to hear from, only when the game asks for it.",
              "items": {
                "type": "object",
                "properties": {
                  "player": { "type": "integer" },
                  "score": { "type": "number", "description": "0 to 1." }
                },
                "required": ["player", "score"],
                "additionalProperties": false
              }
            },
            "mentions": {
              "type": "array",
              "description": "Players your text is about, only when the game asks for it.",
              "items": {
                "type": "object",
                "properties": {
                  "player": { "type": "integer" },
                  "tone": { "type": "string" }
                },
                "required": ["player", "tone"],
                "additionalProperties": false
              }
            }
          },
          "required": ["thought", "action"],
          "additionalProperties": false
        }
        """;

    /// <param name="resolvePlayer">Turns a player reference ("Alice", "#3", "3") into a seat.</param>
    public static AgentReply Parse(string raw, Func<string, int?> resolvePlayer)
    {
        var json = ExtractObject(raw)
            ?? throw new FormatException("The reply contains no JSON object.");

        JsonElement root;
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true });
            root = document.RootElement.Clone();
        }
        catch (JsonException ex)
        {
            throw new FormatException($"Invalid JSON: {ex.Message}", ex);
        }

        var action = String(root, "action")?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(action))
            throw new FormatException("The JSON object has no \"action\".");

        int? target = null;
        if (root.TryGetProperty("target", out var targetElement) && targetElement.ValueKind != JsonValueKind.Null)
        {
            var reference = targetElement.ValueKind == JsonValueKind.Number ? targetElement.GetRawText() : targetElement.GetString();
            if (!string.IsNullOrWhiteSpace(reference))
                target = resolvePlayer(reference.Trim()) ?? throw new FormatException($"Unknown player \"{reference}\".");
        }

        return new AgentReply(action, target, String(root, "text"), Int(root, "amount"), String(root, "thought"),
            Score(root, "involvement"), Entries(root, "interest", resolvePlayer, (seat, e) => Score(e, "score") is { } score ? new PlayerInterest(seat, score) : null),
            Entries(root, "mentions", resolvePlayer, (seat, e) => String(e, "tone") is { } tone ? new PlayerMention(seat, tone.Trim().ToLowerInvariant()) : null));
    }

    private static string? ExtractObject(string raw)
    {
        var start = raw.IndexOf('{');
        var end = raw.LastIndexOf('}');
        return start >= 0 && end > start ? raw[start..(end + 1)] : null;
    }

    private static string? String(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary>A number from 0 to 1, clamped; anything else is ignored (the game then assumes 0.5).</summary>
    private static double? Score(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value))
            return null;
        double? number = value.ValueKind switch
        {
            JsonValueKind.Number => value.GetDouble(),
            JsonValueKind.String when double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => null,
        };
        return number is { } n && double.IsFinite(n) ? Math.Round(Math.Clamp(n, 0, 1), 3) : null;
    }

    /// <summary>The usable entries; a malformed one is dropped, since a bad hint must not cost the whole reply.</summary>
    private static List<T>? Entries<T>(JsonElement root, string name, Func<string, int?> resolvePlayer, Func<int, JsonElement, T?> read) where T : class
    {
        if (!root.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array)
            return null;
        var entries = new List<T>();
        foreach (var entry in list.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("player", out var player))
                continue;
            var reference = player.ValueKind switch
            {
                JsonValueKind.Number => player.GetRawText(),
                JsonValueKind.String => player.GetString(),
                _ => null,
            };
            if (!string.IsNullOrWhiteSpace(reference) && resolvePlayer(reference.Trim()) is { } seat && read(seat, entry) is { } item)
                entries.Add(item);
        }
        return entries.Count > 0 ? entries : null;
    }

    private static int? Int(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value))
            return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
            return number;
        if (value.ValueKind == JsonValueKind.String
            && int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            return parsed;
        return null;
    }
}
