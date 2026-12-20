using System.Text.Json;
using System.Text.Json.Serialization;
using AiArena.Core.Games;

namespace AiArena.Core.Matches;

public static class ArenaJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
    };

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);

    public static T Deserialize<T>(string json) =>
        JsonSerializer.Deserialize<T>(json, Options) ?? throw new JsonException("Empty document.");
}

/// <summary>
/// Rebuilds a game from its configuration and recorded actions, without any agent call.
/// Proves the event log is deterministic and lets old matches be re-rendered.
/// </summary>
public static class MatchReplayer
{
    public static IGameEngine Rebuild(IGameDefinition definition, MatchRecord record)
    {
        var engine = definition.Create(record.Configuration);
        foreach (var recorded in record.Actions)
            engine.Apply(recorded.Action);
        return engine;
    }

    /// <summary>True when replaying the actions reproduces exactly the recorded events and result.</summary>
    public static bool Verify(IGameDefinition definition, MatchRecord record)
    {
        var engine = Rebuild(definition, record);
        return engine.IsOver
            && ArenaJson.Serialize(engine.Events) == ArenaJson.Serialize(record.Events)
            && ArenaJson.Serialize(engine.Result) == ArenaJson.Serialize(record.Result);
    }
}
