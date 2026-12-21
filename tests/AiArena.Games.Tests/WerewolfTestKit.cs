using AiArena.Core.Agents;
using AiArena.Core.Games;
using AiArena.Core.Matches;
using AiArena.Games.Werewolf;

namespace AiArena.Games.Tests;

internal static class WerewolfTestKit
{
    public static WerewolfEngine Create(int players, ulong seed = 1, params (string Key, string Value)[] options) =>
        (WerewolfEngine)new WerewolfDefinition().Create(
            new GameConfiguration(WerewolfDefinition.Type, players, seed, options.ToDictionary(o => o.Key, o => o.Value)));

    public static int[] Seats(WerewolfEngine engine, WerewolfRole role) =>
        Enumerable.Range(0, engine.Configuration.PlayerCount).Where(p => engine.RoleOf(p) == role).ToArray();

    public static bool IsDiscussion(DecisionRequest request) =>
        request.Kind is WerewolfDecisions.DayDiscussion or WerewolfDecisions.WolfChat;

    public static GameAction Speak(DecisionRequest r, string text = "...") => new(r.Player, WerewolfActions.Speak, Text: text);
    public static GameAction Listen(DecisionRequest r) => new(r.Player, WerewolfActions.Wait);
    public static GameAction Sleep(DecisionRequest r, int seconds) => new(r.Player, WerewolfActions.Wait, Amount: seconds);
    public static GameAction Ready(DecisionRequest r, string? lastWord = null) => new(r.Player, WerewolfActions.Ready, Text: lastWord);

    /// <summary>Discussions: everyone is ready at once. Targeted decisions: the first valid target.</summary>
    public static GameAction Default(DecisionRequest request, int? target = null)
    {
        if (IsDiscussion(request))
            return Ready(request);
        var option = request.Options[0];
        return new GameAction(request.Player, option.Kind, option.RequiresTarget ? target ?? option.ValidTargets[0] : null,
            option.Text == TextRequirement.Required ? "..." : null);
    }

    /// <summary>Plays until the game ends or <paramref name="until"/> holds. A null answer means <see cref="Default"/>.</summary>
    public static void DriveActions(WerewolfEngine engine, Func<DecisionRequest, GameAction?> policy, Func<bool>? until = null)
    {
        while (!engine.IsOver && !(until?.Invoke() ?? false))
        {
            foreach (var request in engine.PendingDecisions)
                engine.Apply(policy(request) ?? Default(request));
        }
    }

    /// <summary>Same as <see cref="DriveActions"/>, choosing only the targets of targeted decisions.</summary>
    public static void Drive(WerewolfEngine engine, Func<DecisionRequest, int?> targetPolicy, Func<bool>? until = null) =>
        DriveActions(engine, r => IsDiscussion(r) ? null : Default(r, targetPolicy(r)), until);

    /// <summary>Plays default moves until the first day discussion asks for decisions.</summary>
    public static IReadOnlyList<DecisionRequest> ToDayDiscussion(WerewolfEngine engine)
    {
        Drive(engine, _ => null, until: () => engine.PendingDecisions.Any(r => r.Kind == WerewolfDecisions.DayDiscussion));
        return engine.PendingDecisions;
    }

    /// <summary>Answers the current decisions: <paramref name="moves"/> by seat, <paramref name="others"/> for everyone else.</summary>
    public static void Answer(WerewolfEngine engine, Func<DecisionRequest, GameAction> others, params (int Player, Func<DecisionRequest, GameAction> Move)[] moves)
    {
        foreach (var request in engine.PendingDecisions)
        {
            var move = moves.FirstOrDefault(m => m.Player == request.Player).Move ?? others;
            engine.Apply(move(request));
        }
    }

    public static bool Has(WerewolfEngine engine, string eventType) => engine.Events.Any(e => e.Type == eventType);

    public static List<GameEvent> All(WerewolfEngine engine, string eventType) => engine.Events.Where(e => e.Type == eventType).ToList();

    public static GameEvent DayDiscussionEnd(WerewolfEngine engine) =>
        All(engine, WerewolfEvents.DiscussionEnded).Single(e => e.Phase == WerewolfPhases.Day);

    /// <summary>
    /// Same as <see cref="DriveActions"/>, keeping every action as a match would record it.
    /// Decisions for which <paramref name="fallback"/> holds get the engine's fallback move, marked as such.
    /// </summary>
    public static List<RecordedAction> DriveRecorded(WerewolfEngine engine, Func<DecisionRequest, GameAction?> policy, Func<bool>? until = null,
        Func<DecisionRequest, bool>? fallback = null, List<RecordedAction>? actions = null)
    {
        actions ??= [];
        while (!engine.IsOver && !(until?.Invoke() ?? false))
        {
            foreach (var request in engine.PendingDecisions)
            {
                var isFallback = fallback?.Invoke(request) ?? false;
                var action = isFallback ? engine.CreateFallbackAction(request) : policy(request) ?? Default(request);
                engine.Apply(action);
                actions.Add(new RecordedAction(actions.Count, action, isFallback ? 3 : 1, isFallback,
                    isFallback ? ["x", "x", "x"] : [], TimeSpan.Zero));
            }
        }
        return actions;
    }

    /// <summary>A record of the game so far, finished or not: what the behaviour indicators read.</summary>
    public static MatchRecord Record(WerewolfEngine engine, IReadOnlyList<RecordedAction> actions) => new(
        Guid.NewGuid(),
        engine.Configuration,
        Enumerable.Range(0, engine.Configuration.PlayerCount).Select(p => new AgentDescriptor($"P{p}", "Test", "test")).ToList(),
        actions,
        engine.Events.ToList(),
        engine.Result ?? new GameResult("Unfinished", [], "test"),
        DateTimeOffset.UnixEpoch,
        DateTimeOffset.UnixEpoch);
}
