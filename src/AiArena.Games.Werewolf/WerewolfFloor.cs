using System.Text.Json;
using AiArena.Core.Games;

namespace AiArena.Games.Werewolf;

/// <summary>
/// Day debate with one speaker at a time (<see cref="WerewolfOptions.VeilleurKey"/>). Before each
/// turn the engine describes every candidate with signals; an arbiter outside the engine answers
/// with their urge to speak, and the strongest one is asked: they speak, or pass. When the
/// arbiter is unavailable, the rest of the debate runs on the simulated clock as usual.
/// </summary>
public sealed partial class WerewolfEngine
{
    private const long FloorOpeningMs = 5_000;
    private const long FloorPauseMs = 5_000;
    private const long FloorCloseMs = 30_000;
    private const long FloorPassMs = 1_000;
    private const double MentionDecay = 0.6;

    internal static readonly IReadOnlyList<FloorSignal> FloorSignals = LoadSignals();

    /// <summary>What the messages said about a player, fading with each new message.</summary>
    private sealed class Heard
    {
        public double Accused, Questioned, Answered, Mentioned, Defended, Topic;

        /// <summary>Players this one questioned or accused, who have not spoken since.</summary>
        public readonly HashSet<int> Awaiting = [];

        public void Fade()
        {
            Accused *= MentionDecay;
            Questioned *= MentionDecay;
            Answered *= MentionDecay;
            Mentioned *= MentionDecay;
            Defended *= MentionDecay;
            Topic *= MentionDecay;
        }

        public void Clear() => Accused = Questioned = Answered = Mentioned = Defended = Topic = 0;
    }

    private bool _floorLed;
    private readonly Dictionary<int, Heard> _heard = [];
    private readonly Dictionary<int, int> _passedAt = [];  // Player -> messages published when they passed.
    private readonly Dictionary<int, int> _spokeAt = [];
    private int _floorMessages;
    private int? _lastSpeaker;
    private long _lastMessageMs;
    private double _heat;
    private int[] _accusations = [];
    private string? _floorReasons;
    private readonly List<FloorEvent> _floorLog = [];
    private int _floorLogged;
    private readonly Dictionary<int, IReadOnlyList<PlayerMention>> _mentions = [];  // By sequence of the message.

    private static IReadOnlyList<FloorSignal> LoadSignals()
    {
        using var stream = typeof(WerewolfEngine).Assembly.GetManifestResourceStream("signals.json")
            ?? throw new InvalidOperationException("signals.json is not embedded.");
        return JsonSerializer.Deserialize<List<FloorSignal>>(stream, JsonSerializerOptions.Web)!;
    }

    private void StartFloor()
    {
        _floorLed = true;
        _heard.Clear();
        _passedAt.Clear();
        _spokeAt.Clear();
        _floorMessages = 0;
        _lastSpeaker = null;
        _lastMessageMs = _clockMs;
        _heat = 0;
        foreach (var participant in _participants)
        {
            participant.Activity = Activity.Listening;
            _heard[participant.Player] = new Heard();
        }
        RequestFloor();
    }

    /// <summary>Whoever just spoke, or passed since the last message, waits for another message.</summary>
    private List<int> FloorCandidates() => _participants.Select(p => p.Player)
        .Where(p => p != _lastSpeaker && _passedAt.GetValueOrDefault(p, -1) != _floorMessages)
        .ToList();

    private void RequestFloor()
    {
        _floorReasons = null;
        if (_clockMs >= _phaseStartMs + _phaseDurationMs)
        {
            EndOnTime(_phaseStartMs + _phaseDurationMs);
            return;
        }
        // Too late to type anything: asking someone would be paid for nothing.
        if (_clockMs > _phaseStartMs + _phaseDurationMs - _options.VeilleurClosingMs)
        {
            EndOnTime(_clockMs);
            return;
        }
        var candidates = FloorCandidates();
        if (candidates.Count == 0)
        {
            EndDiscussion("silence");
            return;
        }
        var facts = new DebateFacts(this);
        // The request needs a seat; the answer comes from the arbiter.
        _pending.Add(new DecisionRequest(candidates[0], WerewolfDecisions.Floor,
            [new ActionOption(FloorActions.Urges, NoTargets), new ActionOption(FloorActions.Unavailable, NoTargets)],
            new PhaseClock(_clockMs - _phaseStartMs, _phaseDurationMs),
            new FloorRequest(FloorSignals, candidates.Select(p => new FloorCandidate(p, facts.ValuesOf(p))).ToList(), DebateSoFar())));
    }

    /// <summary>The public story of the match, for the dashboard of the arbiter.</summary>
    private FloorDebate DebateSoFar()
    {
        LogPublicEvents();
        return new FloorDebate(_clockMs / 1000.0,
            Enumerable.Range(0, _roles.Length).Select(p => new FloorSeat(p, WerewolfPrompter.SeatName(p), _alive[p])).ToList(),
            _floorLog.ToList());
    }

    private void LogPublicEvents()
    {
        for (; _floorLogged < _events.Count; _floorLogged++)
        {
            var e = _events[_floorLogged];
            var seconds = e.TimeMs / 1000.0;
            if (e.Type == WerewolfEvents.Speech)
                _floorLog.Add(new FloorEvent("message", seconds, e.Actor!.Value, Text: e.Text, Mentions: _mentions.GetValueOrDefault(e.Sequence)));
            else if (e.Type == WerewolfEvents.VoteCast)
                _floorLog.Add(new FloorEvent("vote", seconds, e.Actor!.Value, e.Target));
            else if (e.Type is WerewolfEvents.PlayerKilled or WerewolfEvents.PlayerEliminated)
                _floorLog.Add(new FloorEvent("out", seconds, e.Target!.Value));
        }
    }

    private void ResolveFloor()
    {
        var request = _pending.Single();
        var action = _submitted.Values.Single();
        _pending.Clear();
        _submitted.Clear();
        if (request.Floor is { } floor)
            GiveFloor(floor, action);
        else
            TakeFloor(_participants.Single(p => p.Player == action.Actor), action);
    }

    private void GiveFloor(FloorRequest floor, GameAction answer)
    {
        if (answer.Kind != FloorActions.Urges)
        {
            _floorLed = false;
            foreach (var participant in _participants)
                participant.Activity = Activity.Deciding;
            OpenOnClock();
            return;
        }

        var urges = floor.Candidates.Select(c =>
            (Candidate: c, Score: answer.Urges?.FirstOrDefault(u => u.Player == c.Player)?.Score is { } s && double.IsFinite(s) ? s : 0)).ToList();
        var best = urges.Max(u => u.Score);
        var silentMs = _clockMs - _lastMessageMs;
        // Somebody has to open the debate, even when nobody is eager to.
        if (best > 0.5 || (_floorMessages == 0 && silentMs >= FloorOpeningMs))
        {
            var tied = urges.Where(u => u.Score >= best - 0.02 && (u.Score > 0.5) == (best > 0.5)).ToList();
            var chosen = tied.Count == 1 ? tied[0].Candidate : _random.Pick(tied).Candidate;
            _floorReasons = ReasonsOf(floor, chosen);
            _pending.Add(new DecisionRequest(chosen.Player, WerewolfDecisions.DayDiscussion,
                [new ActionOption(WerewolfActions.Speak, NoTargets, TextRequirement.Required), new ActionOption(WerewolfActions.Wait, NoTargets)],
                new PhaseClock(_clockMs - _phaseStartMs, _phaseDurationMs)));
            return;
        }
        if (silentMs >= FloorCloseMs)
        {
            EndDiscussion("silence");
            return;
        }
        _clockMs += FloorPauseMs;
        RequestFloor();
    }

    /// <summary>The two signals that weigh most, in words, for the player given the floor only.</summary>
    private static string ReasonsOf(FloorRequest floor, FloorCandidate chosen) => string.Join("; ", floor.Signals
        .Select((s, i) => (s.Reason, Weight: s.Effect == "up" ? s.Importance * chosen.Values[i] : 0))
        .Where(x => x.Reason is not null && x.Weight >= 0.1)
        .OrderByDescending(x => x.Weight)
        .Take(2)
        .Select(x => x.Reason));

    private void TakeFloor(Participant speaker, GameAction action)
    {
        var player = speaker.Player;
        if (_options.Involvement && action.Involvement is { } involvement)
            RecordInvolvement(player, involvement);
        if (_options.Interest)
            RecordInterest(action);

        if (action.Kind != WerewolfActions.Speak)
        {
            _passedAt[player] = _floorMessages;
            _heard[player].Clear();
            LogPublicEvents();
            _floorLog.Add(new FloorEvent("pass", _clockMs / 1000.0, player));
            _clockMs += FloorPassMs;
            RequestFloor();
            return;
        }

        StartTyping(speaker, action.Text!, _options.VeilleurTypingMsPerChar);
        var endMs = _phaseStartMs + _phaseDurationMs;
        if (speaker.At > endMs)
        {
            EndOnTime(endMs);
            return;
        }
        _clockMs = _lastMessageMs = speaker.LastSpokeMs = speaker.SilentFromMs = speaker.At;
        speaker.LastText = speaker.Draft;
        speaker.Draft = null;
        speaker.Activity = Activity.Listening;
        _floorMessages++;
        _lastSpeaker = player;
        _spokeAt[player] = _floorMessages;
        EmitOnChannel(WerewolfEvents.Speech, actor: player, text: speaker.LastText);
        var mentions = MentionsIn(action, speaker.LastText!);
        _mentions[_events[^1].Sequence] = mentions.Select(m => new PlayerMention(m.Key, m.Value)).ToList();
        Hear(player, mentions);
        ForgetInterestIn(player);
        _involvement[player] = 0.5;

        // The others read the message before anyone answers.
        _clockMs = Math.Min(endMs, _clockMs + _options.ReadingBaseMs + (long)speaker.LastText!.Length * _options.ReadingMsPerChar);
        RequestFloor();
    }

    /// <summary>Who the message is about: what its author declared, plus the players it names.</summary>
    private Dictionary<int, string> MentionsIn(GameAction action, string text)
    {
        var mentions = new Dictionary<int, string>();
        foreach (var mention in action.Mentions ?? [])
            if (mention.Player != action.Actor && _heard.ContainsKey(mention.Player) && MentionTones.All.Contains(mention.Tone))
                mentions.TryAdd(mention.Player, mention.Tone);
        foreach (var player in _heard.Keys.Order())
            if (player != action.Actor && !mentions.ContainsKey(player) && Names(text, player))
                mentions[player] = text.Contains('?') ? MentionTones.Question : MentionTones.Mention;
        return mentions;
    }

    private void Hear(int speaker, Dictionary<int, string> mentions)
    {
        _heat = _heat * MentionDecay + (mentions.ContainsValue(MentionTones.Accuse) ? 1 - MentionDecay : 0);
        foreach (var (player, heard) in _heard)
        {
            if (player == speaker)
            {
                heard.Clear();
                heard.Awaiting.UnionWith(mentions.Where(m => m.Value is MentionTones.Accuse or MentionTones.Question).Select(m => m.Key));
                continue;
            }
            heard.Fade();
            if (heard.Awaiting.Remove(speaker))
                heard.Answered = 1;
            switch (mentions.GetValueOrDefault(player))
            {
                case MentionTones.Accuse:
                    heard.Accused = 1;
                    _accusations[player]++;
                    break;
                case MentionTones.Question: heard.Questioned = 1; break;
                case MentionTones.Defend: heard.Defended = 1; break;
                case MentionTones.Mention: heard.Mentioned = 1; break;
            }
            foreach (var wanted in _interests.GetValueOrDefault(player).Wanted ?? [])
                if (wanted.Player == speaker || mentions.ContainsKey(wanted.Player))
                    heard.Topic = Math.Max(heard.Topic, Math.Clamp(wanted.Score, 0, 1) * (wanted.Player == speaker ? 0.5 : 1));
        }
    }

    /// <summary>Everything known when the floor is given, turned into signals from 0 to 1.</summary>
    private sealed class DebateFacts
    {
        private readonly WerewolfEngine _g;
        private readonly int _alive;
        private readonly int _werewolvesLeft;
        private readonly double _specialLeft;
        private readonly List<GameEvent> _speeches;
        private readonly List<GameEvent> _votes;
        private readonly List<GameEvent> _lastVotes;
        private readonly GameEvent? _lastEliminated;
        private readonly List<int> _nightDeaths;
        private readonly bool _nobodyDied;

        public DebateFacts(WerewolfEngine game)
        {
            _g = game;
            var events = game._events;
            _alive = game.AlivePlayers().Count();
            _speeches = events.Where(e => e.Type == WerewolfEvents.Speech).ToList();
            _votes = events.Where(e => e.Type == WerewolfEvents.VoteCast).ToList();
            _lastVotes = _votes.Where(e => e.Round == game._round - 1).ToList();
            _lastEliminated = events.LastOrDefault(e => e.Type == WerewolfEvents.PlayerEliminated && e.Round == game._round - 1);
            _nightDeaths = events.Where(e => e.Type == WerewolfEvents.PlayerKilled && e.Round == game._round).Select(e => e.Target!.Value).ToList();
            _nobodyDied = events.Any(e => e.Type == WerewolfEvents.NoDeath && e.Round == game._round);

            // Only what the village knows: roles of the dead count when they are revealed.
            var revealed = game._options.RevealRoleOnDeath;
            var players = Enumerable.Range(0, game._roles.Length).ToList();
            _werewolvesLeft = game._options.Werewolves - (revealed ? players.Count(p => !game._alive[p] && game._roles[p] == WerewolfRole.Werewolf) : 0);
            var special = players.Where(p => game._roles[p] is not (WerewolfRole.Villager or WerewolfRole.Werewolf)).ToList();
            _specialLeft = special.Count == 0 ? 0 : revealed ? special.Count(p => game._alive[p]) / (double)special.Count : 1;
        }

        public IReadOnlyList<double> ValuesOf(int p)
        {
            var values = Compute(p);
            if (values.Count != FloorSignals.Count)
                throw new InvalidOperationException("signals.json and the computed signals differ.");
            return FloorSignals.Select(s => Math.Round(Math.Clamp(values[s.Name], 0, 1), 3)).ToList();
        }

        private Dictionary<string, double> Compute(int p)
        {
            var o = _g._options;
            var me = _g._participants.Single(x => x.Player == p);
            var heard = _g._heard[p];
            var role = _g._roles[p];
            var others = Math.Max(1, _alive - 1);
            var elapsed = (_g._clockMs - _g._phaseStartMs) / (double)_g._phaseDurationMs;
            var silentMinutes = (_g._clockMs - me.SilentFromMs) / 120_000.0;
            var spokeAt = _g._spokeAt.GetValueOrDefault(p, -1);
            var passedAt = _g._passedAt.GetValueOrDefault(p, -1);
            var messages = _g._floorMessages;

            var mine = _speeches.Where(e => e.Actor == p).ToList();
            var perPlayer = _speeches.Count(e => _g._alive[e.Actor!.Value]) / (double)_alive;
            var todayShare = messages == 0 ? 0 : mine.Count(e => e.Round == _g._round) / (double)messages;

            var myVote = _lastVotes.FirstOrDefault(v => v.Actor == p)?.Target;
            var votedOut = myVote is not null && _lastEliminated?.Target == myVote ? _lastEliminated : null;
            var outRole = votedOut?.Data?.GetValueOrDefault("role");
            var partners = new List<int>();
            if (role == WerewolfRole.Werewolf)
                partners.AddRange(_g.PlayersWith(WerewolfRole.Werewolf).Where(x => x != p));
            var inLove = _g._lovers is var (a, b) && (p == a || p == b);
            if (inLove)
                partners.Add(_g._lovers!.Value.A == p ? _g._lovers.Value.B : _g._lovers.Value.A);
            var declared = o.Involvement ? _g.CurrentInvolvement(p) : 0.5;

            return new Dictionary<string, double>
            {
                ["accused"] = heard.Accused,
                ["questioned"] = heard.Questioned,
                ["answered"] = heard.Answered,
                ["mentioned"] = heard.Mentioned,
                ["defended"] = heard.Defended,
                ["topic"] = heard.Topic,
                ["partner_targeted"] = partners.Select(x => _g._heard.GetValueOrDefault(x)?.Accused ?? 0).DefaultIfEmpty(0).Max(),
                ["wanted"] = o.Interest ? _g.InterestIn(p) : 0,
                ["accused_total"] = _g._accusations[p] / (2.0 * others),

                ["silent_time"] = silentMinutes * Math.Sqrt(silentMinutes),
                ["silent_messages"] = (messages - Math.Max(0, spokeAt)) / (1.5 * others),
                ["not_spoken_today"] = spokeAt < 0 ? 1 : 0,
                ["spoke_less"] = perPlayer <= 0 ? 0 : 1 - mine.Count / perPlayer,
                ["urge"] = (declared - 0.5) * 2,
                // The answer to their own question gives them the right to come back sooner.
                ["just_spoke"] = spokeAt < 0 ? 0 : Math.ScaleB(1, -(messages - spokeAt)) * (1 - heard.Answered),
                ["just_passed"] = passedAt < 0 ? 0 : Math.ScaleB(1, -(messages - passedAt)),
                ["spoke_more"] = messages < 3 ? 0 : (todayShare * _alive - 1) / 2,
                ["no_urge"] = (0.5 - declared) * 2,
                ["long_messages"] = mine.Count == 0 ? 0 : mine.Average(e => e.Text!.Length) / o.MaxSpeechLength,

                ["votes_last"] = _lastVotes.Count(v => v.Target == p) / (_alive / 2.0),
                ["votes_total"] = _votes.Count(v => v.Target == p) / (double)_alive,
                ["voter_spoke"] = _g._lastSpeaker is { } s && _lastVotes.Any(v => v.Actor == s && v.Target == p) ? 1 : 0,
                ["my_suspect_spoke"] = _g._lastSpeaker is { } t && myVote == t ? 1 : 0,
                ["voted_wrong"] = outRole is not null && outRole != nameof(WerewolfRole.Werewolf) ? 1 : 0,
                ["voted_right"] = outRole == nameof(WerewolfRole.Werewolf) ? 1 : 0,
                ["victim_link"] = _nightDeaths.Any(d => _votes.Any(v => (v.Actor == d && v.Target == p) || (v.Actor == p && v.Target == d))) ? 1 : 0,

                ["secret"] = SecretOf(p, mine.LastOrDefault()?.Sequence ?? -1),
                ["is_werewolf"] = role == WerewolfRole.Werewolf ? 1 : 0,
                ["has_power"] = role is WerewolfRole.Villager or WerewolfRole.Werewolf || _g._powersLost ? 0 : 1,
                ["in_love"] = inLove ? 1 : 0,
                ["is_mayor"] = _g._mayor == p ? 1 : 0,
                ["lost_election"] = _g._candidates.Contains(p) && _g._mayor != p ? 1 : 0,
                ["crow_marked"] = _g._crowMark == p ? 1 : 0,
                ["revealed_idiot"] = _g._revealedIdiots.Contains(p) ? 1 : 0,

                ["room_silent"] = (_g._clockMs - _g._lastMessageMs) / 20_000.0,
                ["time_short"] = (elapsed - 0.6) / 0.4,
                ["heated"] = _g._heat,
                ["day"] = (_g._round - 1) / 4.0,
                ["few_alive"] = 1 - _alive / (double)_g._roles.Length,
                ["deaths_last_night"] = _nightDeaths.Count / 2.0,
                ["nobody_died"] = _nobodyDied ? 1 : 0,
                ["werewolves_left"] = _werewolvesLeft / (double)o.Werewolves,
                ["special_roles_left"] = _specialLeft,
                ["powers_lost"] = _g._powersLost ? 1 : 0,
                // A wrong vote then a night attack would make the werewolves at least as many as the others.
                ["decisive_vote"] = 2 * _werewolvesLeft + 2 >= _alive ? 1 : 2 * _werewolvesLeft + 4 >= _alive ? 0.5 : 0,
            };
        }

        /// <summary>The strongest thing a player learned alone since their last public message.</summary>
        private double SecretOf(int p, int since) => _g._events
            .Where(e => e.Sequence > since && e.Visibility == EventVisibility.Restricted && e.Audience.Contains(p))
            .Select(e => e.Type switch
            {
                WerewolfEvents.SeerResult => e.Data?["team"] == WerewolfTeams.Werewolves ? 1 : 0.5,
                WerewolfEvents.FoxResult => e.Data?["found"] == "True" ? 0.8 : 0.5,
                WerewolfEvents.LittleGirlSpied => 0.7,
                WerewolfEvents.WitchHealed or WerewolfEvents.WitchPoisoned or WerewolfEvents.ElderResisted => 0.5,
                WerewolfEvents.WitchSawVictim => 0.3,
                WerewolfEvents.DoctorProtected => 0.2,
                WerewolfEvents.LoversLinked => 0.1,
                _ => 0,
            })
            .DefaultIfEmpty(0).Max();
    }
}
