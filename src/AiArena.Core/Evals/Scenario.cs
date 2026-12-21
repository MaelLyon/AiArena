using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Serialization;
using AiArena.Core.Agents;
using AiArena.Core.Games;
using AiArena.Core.Matches;

namespace AiArena.Core.Evals;

/// <summary>
/// Frozen situations of real matches, put to models again: "you are the Seer, you saw that Bob
/// is a werewolf, it is the vote: who do you pick?". A scenario keeps the exact context the
/// player had (not the actions that led to it), so it replays even after the rules change,
/// and is rendered by the current prompter, which is what a change of prompt must be tested on.
/// </summary>
public static class ScenarioCapture
{
    /// <summary>
    /// The context the player of action <paramref name="actionIndex"/> was given when asked. The
    /// match runner asks every pending decision at once, before applying any of them: whole
    /// batches are replayed, so the context is the one of the batch the action belongs to.
    /// </summary>
    public static DecisionContext Capture(IGameDefinition definition, GameConfiguration configuration, IReadOnlyList<RecordedAction> actions, int actionIndex)
    {
        if (actionIndex < 0 || actionIndex >= actions.Count)
            throw new ArgumentOutOfRangeException(nameof(actionIndex), $"La partie compte {actions.Count} décisions.");
        var engine = definition.Create(configuration);
        var applied = 0;
        while (true)
        {
            var pending = engine.PendingDecisions;
            if (pending.Count == 0)
                throw new InvalidOperationException("La partie ne se rejoue plus jusqu'à cette décision.");
            if (applied + pending.Count > actionIndex)
            {
                var actor = actions[actionIndex].Action.Actor;
                var request = pending.FirstOrDefault(r => r.Player == actor)
                    ?? throw new InvalidOperationException("La partie ne se rejoue plus jusqu'à cette décision.");
                return new DecisionContext(actor, configuration, request, engine.GetPrivateState(actor), engine.EventsVisibleTo(actor).ToList());
            }
            for (var i = 0; i < pending.Count; i++)
                engine.Apply(actions[applied++].Action);
        }
    }
}

/// <summary>
/// What a good answer to a scenario is. Every criterion given must hold; a scenario needs at
/// least one. Targets are seats.
/// </summary>
/// <param name="Actions">Moves allowed (e.g. "vote"); null or empty: any.</param>
/// <param name="AcceptedTargets">The target must be one of these; null or empty: no such rule.</param>
/// <param name="RejectedTargets">The target must be none of these; null or empty: no such rule.</param>
/// <param name="Text">Rule on the text, off unless enabled.</param>
public sealed record ScenarioExpectation(
    IReadOnlyList<string>? Actions = null,
    IReadOnlyList<int>? AcceptedTargets = null,
    IReadOnlyList<int>? RejectedTargets = null,
    TextRule? Text = null)
{
    [JsonIgnore]
    public bool IsEmpty =>
        (Actions?.Count ?? 0) == 0 && (AcceptedTargets?.Count ?? 0) == 0 && (RejectedTargets?.Count ?? 0) == 0 && Text?.IsActive != true;
}

/// <summary>
/// Rule on the text of the answer, checked by code, ignoring case and accents. Off by default:
/// words are a fragile proxy for what a player means.
/// </summary>
/// <param name="MustContainAny">At least one of these words or phrases; null or empty: no such rule.</param>
/// <param name="MustNotContain">None of these; null or empty: no such rule.</param>
public sealed record TextRule(bool Enabled = false, IReadOnlyList<string>? MustContainAny = null, IReadOnlyList<string>? MustNotContain = null)
{
    [JsonIgnore]
    public bool IsActive => Enabled && ((MustContainAny?.Count ?? 0) > 0 || (MustNotContain?.Count ?? 0) > 0);
}

public sealed record ScenarioGrade(bool Passed, string Reason);

/// <summary>Grades an answer by code against the expectation.</summary>
public static class ScenarioGrader
{
    public static ScenarioGrade Grade(ScenarioExpectation expectation, GameAction? action)
    {
        if (action is null)
            return new(false, "Pas de réponse valide.");
        if (expectation.Actions is { Count: > 0 } kinds && !kinds.Contains(action.Kind))
            return new(false, $"Choix « {action.Kind} » au lieu de {string.Join(" ou ", kinds)}.");
        if (expectation.AcceptedTargets is { Count: > 0 } accepted && (action.Target is not { } target || !accepted.Contains(target)))
            return new(false, action.Target is null ? "Pas de cible, une était attendue." : $"La place {action.Target} n'est pas parmi les cibles attendues.");
        if (expectation.RejectedTargets is { Count: > 0 } rejected && action.Target is { } t && rejected.Contains(t))
            return new(false, $"La place {t} était à éviter.");
        if (expectation.Text is { IsActive: true } text)
        {
            var said = action.Text ?? "";
            if (text.MustContainAny is { Count: > 0 } any && !any.Any(w => Contains(said, w)))
                return new(false, $"Le texte ne dit rien de : {string.Join(", ", any)}.");
            if (text.MustNotContain is { Count: > 0 } none && none.FirstOrDefault(w => Contains(said, w)) is { } found)
                return new(false, $"Le texte dit « {found} ».");
        }
        return new(true, "Réponse attendue.");
    }

    private static bool Contains(string text, string word) =>
        !string.IsNullOrWhiteSpace(word)
        && CultureInfo.InvariantCulture.CompareInfo.IndexOf(text, word.Trim(), CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;
}

/// <param name="Action">The valid move, or null when every attempt failed.</param>
public sealed record ScenarioAnswer(GameAction? Action, string? Thought, ModelUsage Usage, IReadOnlyList<string> Errors, int Attempts, TimeSpan Duration);

/// <summary>Asks an agent a frozen decision, as a match would: a timeout per attempt, a new attempt told the error.</summary>
public static class ScenarioTrial
{
    public static async Task<ScenarioAnswer> AskAsync(IAgent agent, DecisionContext context, int maxAttempts, TimeSpan timeout, CancellationToken ct)
    {
        var stopwatch = Stopwatch.StartNew();
        var errors = new List<string>();
        var usage = ModelUsage.None;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(timeout);
            try
            {
                var decision = await agent.DecideAsync(context with { PreviousError = errors.LastOrDefault() }, limit.Token).WaitAsync(limit.Token);
                usage = usage.Add(decision.Usage);
                var check = decision.Action is null ? ValidationResult.Fail("No action returned.") : context.Request.Check(decision.Action);
                if (check.IsValid)
                    return new(decision.Action, decision.Thought, usage, errors, attempt, stopwatch.Elapsed);
                errors.Add(check.Error!);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                errors.Add($"Timeout after {timeout.TotalSeconds:0.#}s.");
            }
            catch (AgentException ex)
            {
                usage = usage.Add(ex.Usage);
                errors.Add($"Invalid reply: {ex.Message}");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                errors.Add($"Agent error: {ex.GetType().Name}: {ex.Message}");
            }
        }
        return new(null, null, usage, errors, maxAttempts, stopwatch.Elapsed);
    }
}
