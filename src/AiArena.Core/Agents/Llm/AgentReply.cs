using System.Globalization;
using System.Text.Json;

namespace AiArena.Core.Agents.Llm;

/// <summary>
/// The JSON object every model must answer with, and its tolerant parser: models wrap JSON
/// in code fences, add prose around it, quote numbers or name players instead of giving seats.
/// </summary>
public sealed record AgentReply(string Action, int? Target, string? Text, int? Amount, string? Thought, double? Involvement = null)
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
            "involvement": { "type": "number", "description": "How much you want to take part right now, 0 to 1." }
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

        return new AgentReply(action, target, String(root, "text"), Int(root, "amount"), String(root, "thought"), ParseInvolvement(root));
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
    private static double? ParseInvolvement(JsonElement root)
    {
        if (!root.TryGetProperty("involvement", out var value))
            return null;
        double? number = value.ValueKind switch
        {
            JsonValueKind.Number => value.GetDouble(),
            JsonValueKind.String when double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => null,
        };
        return number is { } n && double.IsFinite(n) ? Math.Round(Math.Clamp(n, 0, 1), 3) : null;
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
