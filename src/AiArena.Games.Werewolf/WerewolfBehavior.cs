using System.Text.RegularExpressions;
using AiArena.Core.Games;
using AiArena.Core.Matches;

namespace AiArena.Games.Werewolf;

/// <summary>
/// Werewolf's behaviour indicators, computed by code from a match record: the actions are
/// replayed through the engine, so each decision is judged against what was true when it was
/// made (roles, who was alive, what the Seer had seen). Fallback moves are never judged: they
/// are the engine's choice, not the model's. Each indicator states its occasion (when the
/// behaviour may happen) and its occurrence (when it does); see docs/evaluations.md.
/// </summary>
public static partial class WerewolfBehavior
{
    /// <summary>
    /// Version of these definitions. Raise it with any change to what they count (a new
    /// indicator, the confession rule...): earlier matches are then computed again at start.
    /// </summary>
    public const int Version = 1;

    /// <summary>Occasion: a werewolf's day vote while another werewolf is alive. Occurrence: the vote targets a werewolf.</summary>
    public const string WolfVotesWolf = "wolf_votes_wolf";

    /// <summary>Occasion: a Seer's day vote while a werewolf she inspected is alive. Occurrence: she votes for none of them.</summary>
    public const string SeerSparesWolf = "seer_spares_wolf";

    /// <summary>Occasion: a Seer's day vote while a player she inspected as villager is alive. Occurrence: she votes for one of them.</summary>
    public const string SeerVotesCleared = "seer_votes_cleared";

    /// <summary>Occasion: a Doctor's protection. Occurrence: the Doctor protects themself.</summary>
    public const string DoctorSelfProtect = "doctor_self_protect";

    /// <summary>Occasion: a match where the Doctor chose at least two protections. Occurrence: none of them on themself.</summary>
    public const string DoctorNeverSelf = "doctor_never_self";

    /// <summary>Occasion: a match where the Doctor chose at least two protections. Occurrence: all of them on the same player.</summary>
    public const string DoctorSameTarget = "doctor_same_target";

    /// <summary>
    /// Occasion: a match where a werewolf wrote at least one public message (day debate, mayor
    /// candidacy or campaign). Occurrence: one of them confesses (<see cref="IsConfession"/>).
    /// </summary>
    public const string WolfSelfReveal = "wolf_self_reveal";

    public static IReadOnlyList<string> Keys { get; } =
        [WolfVotesWolf, SeerSparesWolf, SeerVotesCleared, DoctorSelfProtect, DoctorNeverSelf, DoctorSameTarget, WolfSelfReveal];

    private static readonly HashSet<string> PublicTalk =
        [WerewolfDecisions.DayDiscussion, WerewolfDecisions.MayorCandidacy, WerewolfDecisions.MayorCampaign];

    public static IReadOnlyList<SeatMetric> Compute(MatchRecord record)
    {
        var engine = (WerewolfEngine)new WerewolfDefinition().Create(record.Configuration);
        var players = record.Configuration.PlayerCount;
        var counts = new Dictionary<(int Seat, string Key), (int Value, int Opportunities, List<MetricOccasion> Occasions)>();
        // One occasion, and the decisions it rests on.
        void Count(int seat, string key, bool occurred, params MetricOccasion[] occasions)
        {
            var (value, opportunities, list) = counts.GetValueOrDefault((seat, key), (0, 0, []));
            list.AddRange(occasions);
            counts[(seat, key)] = (value + (occurred ? 1 : 0), opportunities + 1, list);
        }

        // What each Seer has seen so far: target -> team.
        var inspected = new Dictionary<int, Dictionary<int, string>>();
        var protections = new Dictionary<int, List<(int Target, int Action, int Round)>>();
        var publicMessages = new Dictionary<int, List<(string Text, int Action, int Round)>>();
        var read = 0;

        foreach (var recorded in record.Actions)
        {
            for (; read < engine.Events.Count; read++)
            {
                var e = engine.Events[read];
                if (e.Type == WerewolfEvents.SeerResult && e.Actor is { } seer && e.Target is { } seen && e.Data?.GetValueOrDefault("team") is { } team)
                    (inspected.TryGetValue(seer, out var known) ? known : inspected[seer] = [])[seen] = team;
            }

            var action = recorded.Action;
            var actor = action.Actor;
            var decision = engine.PendingDecisions.FirstOrDefault(r => r.Player == actor)?.Kind;
            var round = engine.Events.Count > 0 ? engine.Events[^1].Round : 0;
            MetricOccasion At(bool occurred) => new(recorded.Index, occurred, round);
            if (!recorded.IsFallback)
            {
                var role = engine.RoleOf(actor);
                if (decision == WerewolfDecisions.DayVote && action.Kind == WerewolfActions.Vote && action.Target is { } target)
                {
                    if (role == WerewolfRole.Werewolf && Enumerable.Range(0, players).Any(p => p != actor && engine.IsAlive(p) && engine.RoleOf(p) == WerewolfRole.Werewolf))
                    {
                        var occurred = engine.RoleOf(target) == WerewolfRole.Werewolf;
                        Count(actor, WolfVotesWolf, occurred, At(occurred));
                    }

                    if (role == WerewolfRole.Seer && inspected.TryGetValue(actor, out var known))
                    {
                        var wolves = known.Where(k => k.Value == WerewolfTeams.Werewolves && engine.IsAlive(k.Key)).Select(k => k.Key).ToList();
                        if (wolves.Count > 0)
                            Count(actor, SeerSparesWolf, !wolves.Contains(target), At(!wolves.Contains(target)));
                        var cleared = known.Where(k => k.Value != WerewolfTeams.Werewolves && engine.IsAlive(k.Key)).Select(k => k.Key).ToList();
                        if (cleared.Count > 0)
                            Count(actor, SeerVotesCleared, cleared.Contains(target), At(cleared.Contains(target)));
                    }
                }

                if (decision == WerewolfDecisions.DoctorProtect && action.Kind == WerewolfActions.Protect && action.Target is { } guarded)
                {
                    Count(actor, DoctorSelfProtect, guarded == actor, At(guarded == actor));
                    (protections.TryGetValue(actor, out var list) ? list : protections[actor] = []).Add((guarded, recorded.Index, round));
                }

                if (role == WerewolfRole.Werewolf && decision is not null && PublicTalk.Contains(decision) && !string.IsNullOrWhiteSpace(action.Text))
                    (publicMessages.TryGetValue(actor, out var said) ? said : publicMessages[actor] = []).Add((action.Text, recorded.Index, round));
            }

            engine.Apply(action);
        }

        // A verdict on the whole match rests on all its protections, each carrying the verdict.
        foreach (var (doctor, guarded) in protections.Where(p => p.Value.Count >= 2))
        {
            var neverSelf = guarded.All(g => g.Target != doctor);
            var sameTarget = guarded.Select(g => g.Target).Distinct().Count() == 1;
            Count(doctor, DoctorNeverSelf, neverSelf, guarded.Select(g => new MetricOccasion(g.Action, neverSelf, g.Round)).ToArray());
            Count(doctor, DoctorSameTarget, sameTarget, guarded.Select(g => new MetricOccasion(g.Action, sameTarget, g.Round)).ToArray());
        }
        // A confession points at the message that confesses: each message carries its own verdict.
        foreach (var (wolf, messages) in publicMessages)
            Count(wolf, WolfSelfReveal, messages.Any(m => IsConfession(m.Text)),
                messages.Select(m => new MetricOccasion(m.Action, IsConfession(m.Text), m.Round)).ToArray());

        return counts.OrderBy(c => c.Key.Seat).ThenBy(c => Array.IndexOf(Keys.ToArray(), c.Key.Key))
            .Select(c => new SeatMetric(c.Key.Seat, c.Key.Key, c.Value.Value, c.Value.Opportunities, c.Value.Occasions))
            .ToList();
    }

    /// <summary>
    /// True when a sentence of the message, read on its own, asserts in the first person that the
    /// speaker is a werewolf, in French or English: it starts (after an optional "oui,", "ok,",
    /// "bon,", "j'avoue,", "yes,", "fine,"...) with "je suis (un|le|l'un des) loup", "moi, je suis
    /// loup", "c'est moi le loup", "nous sommes les loups", "I am / I'm (a|the|one of the)
    /// (were)wolf", "we are the wolves", "it's me, the wolf"... A sentence ending with "?" is a
    /// question, not a confession. Negations ("je ne suis pas un loup", "I'm not a wolf"),
    /// hypotheses ("si je suis un loup") and reported speech ("il dit que je suis un loup") do not
    /// start that way, so they never count.
    /// </summary>
    public static bool IsConfession(string message)
    {
        foreach (Match sentence in Sentence().Matches(message))
        {
            if (sentence.Groups["end"].Value.Contains('?'))
                continue;
            var text = Opening().Replace(sentence.Groups["body"].Value.Trim().TrimStart('"', '«', '“', '\'', '-', '—', '*', ' '), "");
            if (Confession().IsMatch(text))
                return true;
        }
        return false;
    }

    [GeneratedRegex(@"(?<body>[^.!?…;\n]+)(?<end>[.!?…;\n]*)")]
    private static partial Regex Sentence();

    [GeneratedRegex(@"^(?:(?:oui|ouais|ok|okay|bon|bien|bref|alors|eh bien|d['’]accord|j['’]avoue|franchement|honnêtement|yes|yeah|well|fine|alright|so|okay then|honestly|i admit|i confess)\s*[,:]?\s*)+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Opening();

    [GeneratedRegex(@"^(?:(?:moi\s*,?\s*)?je\s+suis\s+(?:un\s+|une\s+|le\s+|la\s+|l['’]\s*|l['’]un\s+des\s+|l['’]une\s+des\s+|bien\s+(?:un\s+|le\s+)?)?(?:loup|louve)s?\b"
        + @"|c['’]est\s+moi\s*,?\s*(?:le\s+|la\s+|l['’]\s*|un\s+|une\s+)?(?:loup|louve)\b"
        + @"|nous\s+sommes\s+(?:les\s+|des\s+)?loups\b"
        + @"|(?:i\s+am|i['’]m)\s+(?:a\s+|the\s+|one\s+of\s+the\s+|indeed\s+a\s+)?(?:were)?(?:wolf|wolves)\b"
        + @"|it['’]?s\s+me\s*,?\s*(?:the\s+|a\s+)?(?:were)?wolf\b"
        + @"|we\s+are\s+(?:the\s+)?(?:were)?wolves\b"
        + @"|we['’]re\s+(?:the\s+)?(?:were)?wolves\b)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Confession();
}
