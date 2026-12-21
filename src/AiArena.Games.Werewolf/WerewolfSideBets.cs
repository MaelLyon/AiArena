using AiArena.Core.Games;

namespace AiArena.Games.Werewolf;

/// <summary>
/// Short bets during a Werewolf match: who the village votes out, who the werewolves devour,
/// who a player votes for, who the Seer or the Doctor picks, whether someone dies tonight,
/// who of two players dies first. The question uses what is on screen; the events to come
/// give the answer and the moment it airs.
/// </summary>
internal static class WerewolfSideBets
{
    private const string Other = "other";
    private const string None = "none";

    private static readonly HashSet<string> Deaths =
        [WerewolfEvents.PlayerKilled, WerewolfEvents.PlayerEliminated, WerewolfEvents.LoverDied, WerewolfEvents.HunterShot];

    public static IReadOnlyList<SideBet> Propose(IReadOnlyList<GameEvent> events, int aired, string language, Random random)
    {
        var fr = language.StartsWith("fr", StringComparison.OrdinalIgnoreCase);
        var state = State.Of(events, aired);
        if (state is null || state.Ended)
            return [];
        var bets = new List<SideBet>();
        var alive = state.Alive();

        if (state.Night)
        {
            var dawn = Find(events, aired, e => e.Type is WerewolfEvents.DayStarted or WerewolfEvents.GameEnded);
            var end = dawn ?? events.Count;
            if (!state.WolvesChose && Find(events, aired, end, e => e.Type == WerewolfEvents.WolvesChoseVictim) is { } kill)
                bets.Add(Players(fr ? "Qui les loups vont-ils dévorer ?" : "Who will the werewolves devour?",
                    alive.Where(p => !state.Wolves.Contains(p)).ToList(), kill, events[kill].Target, null, fr, random));
            foreach (var (role, type, frTitle, enTitle) in new[]
            {
                ("Seer", WerewolfEvents.SeerResult, "Qui la voyante va-t-elle sonder ?", "Who will the Seer look at?"),
                ("Doctor", WerewolfEvents.DoctorProtected, "Qui le docteur va-t-il protéger ?", "Who will the Doctor protect?"),
            })
            {
                if (state.Roles.Where(r => r.Value == role).Select(r => (int?)r.Key).FirstOrDefault() is { } seat && state.IsAlive(seat)
                    && !state.NightActions.Contains(type)
                    && Find(events, aired, end, e => e.Type == type && e.Actor == seat) is { } act)
                    bets.Add(Players(fr ? frTitle : enTitle, alive.Where(p => p != seat || role == "Doctor").ToList(), act,
                        events[act].Target, null, fr, random));
            }
            if (dawn is { } day && events[day].Type == WerewolfEvents.DayStarted
                && Find(events, day, e => e.Type is WerewolfEvents.NoDeath or WerewolfEvents.PlayerKilled) is { } news)
                bets.Add(new SideBet(new BetProposal(fr ? "Y aura-t-il un mort cette nuit ?" : "Will someone die tonight?",
                    [new("yes", fr ? "Oui" : "Yes"), new("no", fr ? "Non" : "No")]),
                    news, events[news].Type == WerewolfEvents.PlayerKilled ? "yes" : "no"));
        }
        else if (!state.VoteStarted)
        {
            var dusk = Find(events, aired, e => e.Type is WerewolfEvents.NightStarted or WerewolfEvents.GameEnded);
            var end = dusk ?? events.Count;
            var vote = Find(events, aired, end, e => e.Type is WerewolfEvents.PlayerEliminated or WerewolfEvents.IdiotRevealed);
            if (vote is { } eliminated)
                bets.Add(Players(fr ? "Qui sera éliminé au vote ?" : "Who will the village vote out?", alive, eliminated,
                    events[eliminated].Target, fr ? "Personne" : "Nobody", fr, random));
            else if (dusk is { } night && Find(events, aired, night, e => e.Type == WerewolfEvents.VoteCast) is not null)
                bets.Add(Players(fr ? "Qui sera éliminé au vote ?" : "Who will the village vote out?", alive, night,
                    null, fr ? "Personne" : "Nobody", fr, random));

            if (alive.Count > 2)
            {
                var voter = alive[random.Next(alive.Count)];
                if (Find(events, aired, end, e => e.Type == WerewolfEvents.VoteCast && e.Actor == voter) is { } ballot)
                {
                    var name = WerewolfPrompter.SeatName(voter);
                    bets.Add(Players(fr ? $"Pour qui va voter {name} ?" : $"Who will {name} vote for?",
                        alive.Where(p => p != voter).ToList(), ballot, events[ballot].Target, null, fr, random));
                }
            }
        }

        if (alive.Count > 3)
        {
            var pair = alive.OrderBy(_ => random.Next()).Take(2).OrderBy(p => p).ToList();
            var first = Find(events, aired, e => (Deaths.Contains(e.Type) && e.Target is { } t && pair.Contains(t)) || e.Type == WerewolfEvents.GameEnded);
            if (first is { } settled)
            {
                var (a, b) = (WerewolfPrompter.SeatName(pair[0]), WerewolfPrompter.SeatName(pair[1]));
                var winner = events[settled].Type == WerewolfEvents.GameEnded ? None : Seat(events[settled].Target!.Value);
                bets.Add(new SideBet(new BetProposal(fr ? $"Qui mourra en premier : {a} ou {b} ?" : $"Who dies first: {a} or {b}?",
                    [new(Seat(pair[0]), a), new(Seat(pair[1]), b), new(None, fr ? "Aucun des deux" : "Neither")]), settled, winner));
            }
        }
        return bets.Where(b => b.Proposal.Title.Length <= BetProposal.MaxTitleLength).ToList();
    }

    /// <summary>
    /// A bet on one player among <paramref name="candidates"/>, with "nobody" when given. Past
    /// ten answers, a random few are named and "someone else" covers the rest: the answer
    /// list never gives the result away.
    /// </summary>
    private static SideBet Players(string title, IReadOnlyList<int> candidates, int resolvesAt, int? winner, string? nobody, bool fr, Random random)
    {
        var room = BetProposal.MaxOutcomes - (nobody is null ? 0 : 1);
        var named = candidates.Count <= room ? candidates : candidates.OrderBy(_ => random.Next()).Take(room - 1).OrderBy(p => p).ToList();
        var outcomes = named.Select(p => new BetOutcome(Seat(p), WerewolfPrompter.SeatName(p))).ToList();
        if (named.Count < candidates.Count)
            outcomes.Add(new(Other, fr ? "Quelqu'un d'autre" : "Someone else"));
        if (nobody is not null)
            outcomes.Add(new(None, nobody));
        var won = winner is not { } w ? nobody is null ? null : None
            : named.Contains(w) ? Seat(w)
            : candidates.Contains(w) ? Other
            : null;
        return new SideBet(new BetProposal(title, outcomes), resolvesAt, won);
    }

    private static string Seat(int seat) => $"seat:{seat}";

    private static int? Find(IReadOnlyList<GameEvent> events, int from, Func<GameEvent, bool> match) => Find(events, from, events.Count, match);

    private static int? Find(IReadOnlyList<GameEvent> events, int from, int to, Func<GameEvent, bool> match)
    {
        for (var i = Math.Max(0, from); i < Math.Min(to, events.Count); i++)
            if (match(events[i]))
                return i;
        return null;
    }

    /// <summary>What spectators know once the first events aired: who is alive, roles, the phase.</summary>
    private sealed class State
    {
        public int Players { get; private init; }
        public HashSet<int> Dead { get; } = [];
        public Dictionary<int, string> Roles { get; } = [];
        public HashSet<int> Wolves { get; } = [];
        public bool Night { get; private set; }
        public bool Ended { get; private set; }
        public bool VoteStarted { get; private set; }
        public bool WolvesChose => NightActions.Contains(WerewolfEvents.WolvesChoseVictim);
        public HashSet<string> NightActions { get; } = [];

        public bool IsAlive(int seat) => seat >= 0 && seat < Players && !Dead.Contains(seat);

        public List<int> Alive() => Enumerable.Range(0, Players).Where(p => !Dead.Contains(p)).ToList();

        public static State? Of(IReadOnlyList<GameEvent> events, int aired)
        {
            if (aired <= 0 || events[0].Type != WerewolfEvents.GameStarted
                || !int.TryParse(events[0].Data?.GetValueOrDefault("players"), out var players))
                return null;
            var state = new State { Players = players };
            foreach (var e in events.Take(aired))
            {
                switch (e.Type)
                {
                    case WerewolfEvents.RoleAssigned when e.Actor is { } p && e.Data?.GetValueOrDefault("role") is { } role:
                        state.Roles[p] = role;
                        if (role == "Werewolf")
                            state.Wolves.Add(p);
                        break;
                    case WerewolfEvents.NightStarted:
                        (state.Night, state.VoteStarted) = (true, false);
                        state.NightActions.Clear();
                        break;
                    case WerewolfEvents.DayStarted:
                        state.Night = false;
                        break;
                    case WerewolfEvents.VoteCast:
                        state.VoteStarted = true;
                        break;
                    case WerewolfEvents.WolvesChoseVictim or WerewolfEvents.SeerResult or WerewolfEvents.DoctorProtected:
                        state.NightActions.Add(e.Type);
                        break;
                    case WerewolfEvents.GameEnded:
                        state.Ended = true;
                        break;
                }
                if (Deaths.Contains(e.Type) && e.Target is { } dead)
                    state.Dead.Add(dead);
            }
            return state;
        }
    }
}
