using System.Globalization;
using AiArena.Core.Games;
using AiArena.Core.Randomness;

namespace AiArena.Games.Werewolf;

/// <summary>
/// Werewolf / Mafia rules. Cycle: night (free wolf chat, then simultaneous wolf vote, seer
/// inspection and doctor protection) followed by day (death announcement, free discussion,
/// simultaneous vote). Village wins when no wolf is left; wolves win when they are at least
/// as many as the others; the game is a draw after <see cref="WerewolfOptions.MaxDays"/>.
/// </summary>
/// <remarks>
/// Discussions run on a simulated clock (discrete-event simulation). When a player decides at
/// virtual time t it sees every message published up to t. A message appears after a typing
/// time that depends on its length, so a short "No!" can cut through a long plea. Between
/// messages a player sleeps for a chosen number of seconds, or listens until someone else
/// speaks. Real model latency never moves the clock. A discussion ends when every participant
/// is ready, when nobody has anything left to say, or when its duration is over.
/// </remarks>
public sealed partial class WerewolfEngine : IGameEngine
{
    private enum Step { WolfChat, NightActions, Discussion, MayorVote, Vote, MayorSuccession, Cupid, Spy, Witch, HunterShot, Candidacy, Campaign, TieBreak, Over }

    private enum Activity { Deciding, Typing, Sleeping, Listening }

    private sealed class Participant(int player)
    {
        public int Player { get; } = player;
        public Activity Activity { get; set; } = Activity.Deciding;

        /// <summary>Publish time when typing, wake-up time when sleeping.</summary>
        public long At { get; set; }

        public string? Draft { get; set; }

        /// <summary>The message this player published last, and when.</summary>
        public string? LastText { get; set; }
        public long LastSpokeMs { get; set; } = -1;

        /// <summary>When the silence counted by RisingSilence began.</summary>
        public long SilentFromMs { get; set; }

        /// <summary>Not woken by a message because others were asked first (WakePerMessage).</summary>
        public bool Missed { get; set; }

        public bool Ready { get; set; }
    }

    /// <summary>Whether a message names a player, as a whole word, whatever the case.</summary>
    private static bool Names(string? text, int player) =>
        text is not null && System.Text.RegularExpressions.Regex.IsMatch(
            text, $@"(?<!\p{{L}}){System.Text.RegularExpressions.Regex.Escape(WerewolfPrompter.SeatName(player))}(?!\p{{L}})",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    // Virtual time given to steps that are not discussions, so a broadcast has natural pauses.
    private const long NightActionsMs = 15_000;
    private const long VoteMs = 15_000;
    private const long AnnouncementMs = 5_000;

    private static readonly IReadOnlyList<int> Everyone = [];
    private static readonly IReadOnlyList<int> NoTargets = [];

    private readonly WerewolfOptions _options;
    private readonly DeterministicRandom _random;
    private readonly DeterministicRandom _fallbackRandom;
    private readonly WerewolfRole[] _roles;
    private readonly bool[] _alive;
    private readonly List<GameEvent> _events = [];
    private readonly List<DecisionRequest> _pending = [];
    private readonly Dictionary<int, GameAction> _submitted = [];
    private readonly List<(int Target, string Team)> _inspections = [];

    // Current discussion.
    private readonly List<Participant> _participants = [];
    private EventVisibility _channelVisibility;
    private IReadOnlyList<int> _channelAudience = Everyone;
    private long _phaseStartMs;
    private long _phaseDurationMs;

    // Mayor: current holder, and what follows the appointment of a successor.
    private int? _mayor;
    private Action? _afterSuccession;
    private List<int> _candidates = [];
    private List<GameAction> _tiedVotes = [];

    // Optional roles.
    private (int A, int B)? _lovers;
    private int? _firstLover;
    private bool _spying;
    private bool _lifePotion = true;
    private bool _deathPotion = true;
    private int _nightVictim;
    private int? _nightProtected;
    private bool _elderLife = true;
    private bool _powersLost;
    private readonly HashSet<int> _revealedIdiots = [];
    private int? _crowMark;
    private bool _foxNose = true;

    // Deaths whose consequences (grieving lover, hunter's shot) are still to be played, and what follows.
    private readonly Queue<int> _reactions = new();

    // Involvement: per player, the corrected score, when it was given, and the running correction.
    private double[] _involvement = [];
    private long[] _involvedAtMs = [];
    private double[] _involvementCorrection = [];
    private readonly List<double> _recentInvolvement = [];
    private const int RecentInvolvementCount = 8;
    private const long InvolvementFadeMs = 120_000;

    // Interest: in the current discussion, whom each player wants to hear from, and since when.
    private readonly Dictionary<int, (IReadOnlyList<PlayerInterest> Wanted, long AtMs)> _interests = [];
    private const int MaxInterests = 2;
    private const double InterestWeight = 0.5;

    // RisingSilence: from this silence on, a player is asked even when named players took every turn.
    private const long OverdueSilenceMs = 90_000;
    private readonly HashSet<int> _hunterShots = [];
    private Action? _afterDeaths;

    private Step _step;
    private int _round;
    private long _clockMs;
    private string _phase = WerewolfPhases.Setup;

    internal WerewolfEngine(GameConfiguration configuration, WerewolfOptions options)
    {
        Configuration = configuration;
        _options = options;
        _random = new DeterministicRandom(configuration.Seed);
        // Fallbacks draw from their own stream: replaying recorded actions never consumes it,
        // so it must not share the stream that drives the rules.
        _fallbackRandom = new DeterministicRandom(DeterministicRandom.Derive(configuration.Seed, 0xFA11BAC));

        var count = configuration.PlayerCount;
        _roles = AssignRoles(count);
        _alive = Enumerable.Repeat(true, count).ToArray();
        _involvement = Enumerable.Repeat(0.5, count).ToArray();
        _involvedAtMs = new long[count];
        _involvementCorrection = new double[count];
        _accusations = new int[count];

        Emit(WerewolfEvents.GameStarted, EventVisibility.Public, data: new()
        {
            ["players"] = Str(count),
            ["werewolves"] = Str(options.Werewolves),
            ["seer"] = options.Seer.ToString(),
            ["doctor"] = options.Doctor.ToString(),
            ["discussionSeconds"] = Str(options.DiscussionSeconds),
            ["wolfChatSeconds"] = Str(options.WolfChatSeconds),
        });

        for (var player = 0; player < count; player++)
            Emit(WerewolfEvents.RoleAssigned, EventVisibility.Restricted, [player], actor: player,
                data: new() { ["role"] = _roles[player].ToString() });

        var wolves = PlayersWith(WerewolfRole.Werewolf).ToList();
        Emit(WerewolfEvents.WolvesRevealed, EventVisibility.Restricted, wolves,
            data: new() { ["werewolves"] = string.Join(',', wolves) });

        StartNight();
    }

    public GameConfiguration Configuration { get; }
    public IReadOnlyList<GameEvent> Events => _events;
    public IReadOnlyList<DecisionRequest> PendingDecisions => _pending.Where(r => !_submitted.ContainsKey(r.Player)).ToList();
    public GameResult? Result { get; private set; }

    /// <summary>Current virtual game time.</summary>
    public long ClockMs => _clockMs;

    public WerewolfRole RoleOf(int player) => _roles[player];
    public bool IsAlive(int player) => _alive[player];

    public ValidationResult Validate(GameAction action)
    {
        if (Result is not null)
            return ValidationResult.Fail("The game is over.");

        var request = PendingDecisions.FirstOrDefault(r => r.Player == action.Actor);
        return request is null
            ? ValidationResult.Fail($"No decision is expected from player {action.Actor}.")
            : request.Check(action);
    }

    public void Apply(GameAction action)
    {
        var validation = Validate(action);
        if (!validation.IsValid)
            throw new InvalidGameActionException(validation.Error!);

        _submitted[action.Actor] = action;
        if (_submitted.Count < _pending.Count)
            return;

        switch (_step)
        {
            case Step.Discussion when _floorLed:
                ResolveFloor();
                break;
            case Step.WolfChat:
            case Step.Discussion:
            case Step.Campaign:
                ResolveDiscussionDecisions();
                break;
            case Step.NightActions:
                ResolveNight();
                break;
            case Step.Vote:
                ResolveVote();
                break;
            case Step.MayorVote:
                ResolveMayorVote();
                break;
            case Step.MayorSuccession:
                ResolveSuccession();
                break;
            case Step.Cupid:
                ResolveCupid();
                break;
            case Step.Spy:
                ResolveSpy();
                break;
            case Step.Witch:
                ResolveWitch();
                break;
            case Step.HunterShot:
                ResolveHunterShot();
                break;
            case Step.Candidacy:
                ResolveCandidacy();
                break;
            case Step.TieBreak:
                ResolveTieBreak();
                break;
        }
    }

    public GameAction CreateFallbackAction(DecisionRequest request)
    {
        if (request.Floor is not null)
            return new GameAction(request.Player, FloorActions.Unavailable);
        // In a discussion, a silent agent simply listens.
        var option = request.OptionFor(WerewolfActions.Wait) ?? request.Options[0];
        int? target = option.RequiresTarget ? _fallbackRandom.Pick(option.ValidTargets) : null;
        var text = option.Text == TextRequirement.Required ? "(silence)" : null;
        return new GameAction(request.Player, option.Kind, target, text);
    }

    public IReadOnlyDictionary<string, string> GetPrivateState(int player)
    {
        var state = new Dictionary<string, string>
        {
            ["role"] = _roles[player].ToString(),
            ["team"] = WerewolfTeams.TeamOf(_roles[player]),
            ["alive"] = _alive[player].ToString(),
        };
        if (_roles[player] == WerewolfRole.Werewolf)
            state["werewolves"] = string.Join(',', PlayersWith(WerewolfRole.Werewolf));
        if (_roles[player] == WerewolfRole.Seer && _inspections.Count > 0)
            state["inspections"] = string.Join(',', _inspections.Select(i => $"{i.Target}:{i.Team}"));
        if (_mayor is { } mayor)
            state["mayor"] = Str(mayor);
        if (_options.Involvement)
        {
            state["involvementCorrection"] = _involvementCorrection[player].ToString("0.###", CultureInfo.InvariantCulture);
            state["lastInvolvement"] = _involvement[player].ToString("0.###", CultureInfo.InvariantCulture);
        }
        if (_lovers is var (a, b) && (player == a || player == b || _roles[player] == WerewolfRole.Cupid))
            state["lovers"] = $"{a},{b}";
        if (_roles[player] == WerewolfRole.Witch)
            state["potions"] = string.Join(',', new[] { _lifePotion ? "life" : null, _deathPotion ? "death" : null }.OfType<string>());
        if (_powersLost)
            state["powersLost"] = "True";
        if (_roles[player] == WerewolfRole.Elder)
            state["extraLife"] = _elderLife.ToString();
        if (_roles[player] == WerewolfRole.Fox)
            state["nose"] = _foxNose.ToString();
        if (_revealedIdiots.Count > 0)
            state["revealedIdiots"] = string.Join(',', _revealedIdiots.Order());
        if (_step is Step.WolfChat or Step.Discussion or Step.Campaign && _participants.FirstOrDefault(p => p.Player == player) is { } me)
            state["ready"] = me.Ready.ToString();
        if (_step == Step.Discussion && _floorLed && _pending.Any(r => r.Player == player && r.Floor is null))
        {
            state["floor"] = _floorReasons ?? "";
            state["silentSeconds"] = Str((int)((_clockMs - _participants.Single(p => p.Player == player).SilentFromMs) / 1000));
        }
        return state;
    }

    private WerewolfRole[] AssignRoles(int count)
    {
        var roles = new List<WerewolfRole>();
        roles.AddRange(Enumerable.Repeat(WerewolfRole.Werewolf, _options.Werewolves));
        if (_options.Seer) roles.Add(WerewolfRole.Seer);
        if (_options.Doctor) roles.Add(WerewolfRole.Doctor);
        if (_options.Witch) roles.Add(WerewolfRole.Witch);
        if (_options.Hunter) roles.Add(WerewolfRole.Hunter);
        if (_options.Cupid) roles.Add(WerewolfRole.Cupid);
        if (_options.LittleGirl) roles.Add(WerewolfRole.LittleGirl);
        if (_options.Elder) roles.Add(WerewolfRole.Elder);
        if (_options.Idiot) roles.Add(WerewolfRole.Idiot);
        if (_options.Crow) roles.Add(WerewolfRole.Crow);
        if (_options.Fox) roles.Add(WerewolfRole.Fox);
        roles.AddRange(Enumerable.Repeat(WerewolfRole.Villager, count - roles.Count));
        _random.Shuffle(roles);
        return [.. roles];
    }

    // ---- Night ----------------------------------------------------------------------------

    private void StartNight()
    {
        _round++;
        _phase = WerewolfPhases.Night;
        Emit(WerewolfEvents.NightStarted, EventVisibility.Public);

        var cupid = AlivePlayers().Where(p => _roles[p] == WerewolfRole.Cupid).ToList();
        if (_round == 1 && cupid.Count == 1)
        {
            Begin(Step.Cupid);
            _pending.Add(Single(cupid[0], WerewolfDecisions.CupidFirst, WerewolfActions.Link, AlivePlayers().ToList()));
            return;
        }
        StartWolfNight();
    }

    private void ResolveCupid()
    {
        var link = Submitted(WerewolfActions.Link).Single();
        if (_firstLover is not { } first)
        {
            _firstLover = link.Target;
            Begin(Step.Cupid);
            _pending.Add(Single(link.Actor, WerewolfDecisions.CupidSecond, WerewolfActions.Link,
                AlivePlayers().Where(p => p != link.Target).ToList()));
            return;
        }
        var lovers = (Math.Min(first, link.Target!.Value), Math.Max(first, link.Target!.Value));
        _lovers = lovers;
        Emit(WerewolfEvents.LoversLinked, EventVisibility.Restricted, [link.Actor, lovers.Item1, lovers.Item2],
            actor: link.Actor, data: new() { ["lovers"] = $"{lovers.Item1},{lovers.Item2}" });
        StartWolfNight();
    }

    private bool WolfChatTonight() => AliveWolves().Count > 1 && _options.WolfChatSeconds > 0;

    private void StartWolfNight()
    {
        var girl = AlivePlayers().Where(p => _roles[p] == WerewolfRole.LittleGirl).ToList();
        if (girl.Count == 1 && WolfChatTonight() && !_powersLost)
        {
            Begin(Step.Spy);
            _pending.Add(new DecisionRequest(girl[0], WerewolfDecisions.LittleGirlSpy,
                [new ActionOption(WerewolfActions.Spy, NoTargets), new ActionOption(WerewolfActions.Wait, NoTargets)]));
            return;
        }
        _spying = false;
        StartWolfChatOrActions(null);
    }

    private void ResolveSpy()
    {
        var choice = _submitted.Values.Single();
        _spying = choice.Kind == WerewolfActions.Spy;
        int? spy = null;
        if (_spying)
        {
            spy = choice.Actor;
            Emit(WerewolfEvents.LittleGirlSpied, EventVisibility.Restricted, [choice.Actor], actor: choice.Actor);
            if (_random.NextDouble() < WerewolfOptions.LittleGirlSpottedChance)
                Emit(WerewolfEvents.LittleGirlSpotted, EventVisibility.Restricted, AliveWolves(), target: choice.Actor);
        }
        StartWolfChatOrActions(spy);
    }

    /// <param name="spy">The little girl, who reads the chat without taking part.</param>
    private void StartWolfChatOrActions(int? spy)
    {
        var wolves = AliveWolves();
        if (WolfChatTonight())
            StartDiscussion(Step.WolfChat, wolves, _options.WolfChatSeconds, EventVisibility.Restricted,
                spy is { } girl ? [.. wolves, girl] : wolves);
        else
            StartNightActions();
    }

    private void StartNightActions()
    {
        Begin(Step.NightActions);
        var nonWolves = AlivePlayers().Where(p => _roles[p] != WerewolfRole.Werewolf).ToList();

        foreach (var player in AlivePlayers())
        {
            if (_powersLost && _roles[player] != WerewolfRole.Werewolf)
                continue;
            var others = AlivePlayers().Where(p => p != player).ToList();
            var request = _roles[player] switch
            {
                WerewolfRole.Werewolf => Single(player, WerewolfDecisions.WolfKill, WerewolfActions.Kill, nonWolves),
                WerewolfRole.Crow => new DecisionRequest(player, WerewolfDecisions.CrowMark,
                    [new ActionOption(WerewolfActions.Mark, others), new ActionOption(WerewolfActions.Wait, NoTargets)]),
                WerewolfRole.Fox when _foxNose => new DecisionRequest(player, WerewolfDecisions.FoxSniff,
                    [new ActionOption(WerewolfActions.Sniff, others), new ActionOption(WerewolfActions.Wait, NoTargets)]),
                WerewolfRole.Seer => Single(player, WerewolfDecisions.SeerInspect, WerewolfActions.Inspect,
                    AlivePlayers().Where(p => p != player).ToList()),
                WerewolfRole.Doctor => Single(player, WerewolfDecisions.DoctorProtect, WerewolfActions.Protect,
                    AlivePlayers().ToList()),
                _ => null,
            };
            if (request is not null)
                _pending.Add(request);
        }
    }

    private void ResolveNight()
    {
        _clockMs += NightActionsMs;
        var wolves = AliveWolves();
        var wolfVotes = Submitted(WerewolfActions.Kill);
        var leaders = Leaders(wolfVotes);
        var victim = leaders.Count == 1 ? leaders[0] : _random.Pick(leaders);

        // The choices were made together; they are told in the order a game master calls the
        // roles: the Seer and the Fox look, the Doctor guards, then the werewolves strike.
        foreach (var inspection in Submitted(WerewolfActions.Inspect))
        {
            var target = inspection.Target!.Value;
            var team = WerewolfTeams.TeamOf(_roles[target]);
            _inspections.Add((target, team));
            Emit(WerewolfEvents.SeerResult, EventVisibility.Restricted, [inspection.Actor], actor: inspection.Actor,
                target: target, data: new() { ["team"] = team });
        }

        foreach (var mark in Submitted(WerewolfActions.Mark))
            _crowMark = mark.Target;

        foreach (var sniff in Submitted(WerewolfActions.Sniff))
        {
            var group = Neighbourhood(sniff.Target!.Value);
            var found = group.Any(p => _roles[p] == WerewolfRole.Werewolf);
            if (!found)
                _foxNose = false;
            Emit(WerewolfEvents.FoxResult, EventVisibility.Restricted, [sniff.Actor], actor: sniff.Actor, target: sniff.Target,
                data: new() { ["found"] = found.ToString(), ["players"] = string.Join(',', group) });
        }

        int? protectedPlayer = null;
        foreach (var protection in Submitted(WerewolfActions.Protect))
        {
            protectedPlayer = protection.Target;
            Emit(WerewolfEvents.DoctorProtected, EventVisibility.Restricted, [protection.Actor],
                actor: protection.Actor, target: protection.Target);
        }

        foreach (var vote in wolfVotes)
            Emit(WerewolfEvents.WolfVote, EventVisibility.Restricted, wolves, actor: vote.Actor, target: vote.Target);
        Emit(WerewolfEvents.WolvesChoseVictim, EventVisibility.Restricted, wolves, target: victim,
            data: new() { ["tieBroken"] = (leaders.Count > 1).ToString() });

        var witch = AlivePlayers().Where(p => _roles[p] == WerewolfRole.Witch).ToList();
        if (witch.Count == 1 && (_lifePotion || _deathPotion) && !_powersLost)
        {
            (_nightVictim, _nightProtected) = (victim, protectedPlayer);
            Emit(WerewolfEvents.WitchSawVictim, EventVisibility.Restricted, witch, target: victim);
            Begin(Step.Witch);
            var options = new List<ActionOption>();
            if (_lifePotion) options.Add(new ActionOption(WerewolfActions.Heal, [victim]));
            if (_deathPotion) options.Add(new ActionOption(WerewolfActions.Poison, AlivePlayers().Where(p => p != witch[0]).ToList()));
            options.Add(new ActionOption(WerewolfActions.Wait, NoTargets));
            _pending.Add(new DecisionRequest(witch[0], WerewolfDecisions.WitchPotion, options));
            return;
        }

        StartDay(victim == protectedPlayer ? [] : Attacked(victim));
    }

    /// <summary>Who dies of the werewolves' attack: nobody when the Elder spends their extra life.</summary>
    private List<int> Attacked(int victim)
    {
        if (_roles[victim] != WerewolfRole.Elder || !_elderLife)
            return [victim];
        _elderLife = false;
        Emit(WerewolfEvents.ElderResisted, EventVisibility.Restricted, [victim], target: victim);
        return [];
    }

    /// <summary>A player and their nearest living neighbours on each side of the table.</summary>
    private List<int> Neighbourhood(int target)
    {
        var alive = AlivePlayers().ToList();
        var i = alive.IndexOf(target);
        var n = alive.Count;
        return new[] { alive[(i - 1 + n) % n], target, alive[(i + 1) % n] }.Distinct().Order().ToList();
    }

    /// <summary>The village killed the Elder: from now on, villagers have no power.</summary>
    private void KilledByVillage(int player)
    {
        if (_roles[player] != WerewolfRole.Elder || _powersLost)
            return;
        _powersLost = true;
        Emit(WerewolfEvents.PowersLost, EventVisibility.Public, actor: player);
    }

    private void ResolveWitch()
    {
        var choice = _submitted.Values.Single();
        var deaths = new List<int>();
        var healed = false;
        switch (choice.Kind)
        {
            case WerewolfActions.Heal:
                _lifePotion = false;
                healed = true;
                Emit(WerewolfEvents.WitchHealed, EventVisibility.Restricted, [choice.Actor], actor: choice.Actor, target: choice.Target);
                break;
            case WerewolfActions.Poison:
                _deathPotion = false;
                Emit(WerewolfEvents.WitchPoisoned, EventVisibility.Restricted, [choice.Actor], actor: choice.Actor, target: choice.Target);
                break;
        }
        if (!healed && _nightVictim != _nightProtected)
            deaths.AddRange(Attacked(_nightVictim));
        if (choice.Kind == WerewolfActions.Poison && !deaths.Contains(choice.Target!.Value))
            deaths.Add(choice.Target!.Value);
        StartDay(deaths, choice.Kind == WerewolfActions.Poison ? choice.Target : null);
    }

    // ---- Day ------------------------------------------------------------------------------

    /// <param name="poisoned">The witch's victim: a villager's kill, which curses the village if it is the Elder.</param>
    private void StartDay(List<int> deaths, int? poisoned = null)
    {
        Begin(Step.Discussion);
        _phase = WerewolfPhases.Day;
        Emit(WerewolfEvents.DayStarted, EventVisibility.Public);

        if (deaths.Count == 0)
        {
            Emit(WerewolfEvents.NoDeath, EventVisibility.Public);
            AnnounceCrowMark();
            OpenDayDiscussion();
            return;
        }
        foreach (var dead in deaths)
        {
            _alive[dead] = false;
            Emit(WerewolfEvents.PlayerKilled, EventVisibility.Public, target: dead, data: RoleData(dead));
        }
        if (poisoned is { } p)
            KilledByVillage(p);
        AnnounceCrowMark();
        AfterDeaths(deaths, OpenDayDiscussion);
    }

    private void AnnounceCrowMark()
    {
        if (_crowMark is { } marked && _alive[marked])
            Emit(WerewolfEvents.CrowMarked, EventVisibility.Public, target: marked);
    }

    /// <summary>The Crow's target, while alive, for the current vote.</summary>
    private int? CrowBonus() => _crowMark is { } marked && _alive[marked] ? marked : null;

    // ---- Consequences of deaths -----------------------------------------------------------

    /// <summary>
    /// Plays what follows deaths, in order: a lover dies of grief, a hunter shoots; then the win
    /// check, a dead mayor's successor, and <paramref name="next"/>.
    /// </summary>
    private void AfterDeaths(IEnumerable<int> dead, Action next)
    {
        foreach (var player in dead)
            _reactions.Enqueue(player);
        _afterDeaths = next;
        ContinueDeaths();
    }

    private void ContinueDeaths()
    {
        while (_reactions.TryDequeue(out var dead))
        {
            if (_lovers is var (a, b) && (dead == a || dead == b))
            {
                var other = dead == a ? b : a;
                if (_alive[other])
                {
                    _alive[other] = false;
                    Emit(WerewolfEvents.LoverDied, EventVisibility.Public, actor: dead, target: other, data: RoleData(other));
                    _reactions.Enqueue(other);
                }
            }
            if (_roles[dead] == WerewolfRole.Hunter && !_powersLost && _hunterShots.Add(dead) && AlivePlayers().Any())
            {
                Begin(Step.HunterShot);
                _pending.Add(Single(dead, WerewolfDecisions.HunterShot, WerewolfActions.Shoot, AlivePlayers().ToList()));
                return;
            }
        }

        if (CheckWin()) return;
        var next = _afterDeaths!;
        _afterDeaths = null;
        if (_mayor is { } mayor && !_alive[mayor])
            StartSuccession(mayor, next);
        else
            next();
    }

    private void ResolveHunterShot()
    {
        var shot = Submitted(WerewolfActions.Shoot).Single();
        var target = shot.Target!.Value;
        _alive[target] = false;
        Emit(WerewolfEvents.HunterShot, EventVisibility.Public, actor: shot.Actor, target: target, data: RoleData(target));
        KilledByVillage(target);
        _reactions.Enqueue(target);
        ContinueDeaths();
    }

    private void OpenDayDiscussion()
    {
        _clockMs += AnnouncementMs;
        if (_options.Mayor && _options.MayorFirst && _mayor is null)
        {
            StartCandidacy();
            return;
        }
        OpenMainDebate();
    }

    private void OpenMainDebate()
    {
        if (_options.DiscussionSeconds > 0)
            StartDiscussion(Step.Discussion, AlivePlayers().ToList(), _options.DiscussionSeconds, EventVisibility.Public, Everyone);
        else
            StartDayVotes();
    }

    /// <summary>After the day discussion: the mayor election when there is no mayor yet, then the vote.</summary>
    private void StartDayVotes()
    {
        if (_options.Mayor && _mayor is null)
            StartMayorVote();
        else
            StartVote();
    }

    private void StartMayorVote(List<int>? candidates = null)
    {
        Begin(Step.MayorVote);
        var eligible = candidates ?? AlivePlayers().ToList();
        foreach (var player in Voters())
            _pending.Add(Single(player, WerewolfDecisions.MayorVote, WerewolfActions.Elect, eligible));
    }

    // ---- Mayor election before the debate (classic rules) ---------------------------------

    private void StartCandidacy()
    {
        Begin(Step.Candidacy);
        foreach (var player in AlivePlayers())
            _pending.Add(new DecisionRequest(player, WerewolfDecisions.MayorCandidacy,
            [
                new ActionOption(WerewolfActions.Run, NoTargets, TextRequirement.Required),
                new ActionOption(WerewolfActions.Wait, NoTargets),
            ]));
    }

    private void ResolveCandidacy()
    {
        _candidates = Submitted(WerewolfActions.Run).Select(a => a.Actor).ToList();
        foreach (var run in Submitted(WerewolfActions.Run))
        {
            var speech = Clip(run.Text!);
            Emit(WerewolfEvents.MayorCandidate, EventVisibility.Public, actor: run.Actor, text: speech);
            // Time for spectators to read the speech.
            _clockMs += Math.Max(3_000, _options.ReadingBaseMs + (long)speech.Length * Math.Max(30, _options.ReadingMsPerChar));
        }

        switch (_candidates.Count)
        {
            case 0:
                // Nobody stands: every living player can be elected.
                StartMayorVote();
                break;
            case 1:
                _mayor = _candidates[0];
                Emit(WerewolfEvents.MayorElected, EventVisibility.Public, target: _mayor, data: new() { ["votes"] = "0", ["unopposed"] = "True" });
                _clockMs += AnnouncementMs;
                OpenMainDebate();
                break;
            default:
                if (_options.MayorCampaignSeconds > 0)
                    StartDiscussion(Step.Campaign, _candidates, _options.MayorCampaignSeconds, EventVisibility.Public, Everyone);
                else
                    StartMayorVote(_candidates);
                break;
        }
    }

    private void ResolveMayorVote()
    {
        _clockMs += VoteMs;
        var votes = Submitted(WerewolfActions.Elect);
        foreach (var vote in votes)
            Emit(WerewolfEvents.MayorVoteCast, EventVisibility.Public, actor: vote.Actor, target: vote.Target);

        var leaders = Leaders(votes);
        var mayor = leaders.Count == 1 ? leaders[0] : _random.Pick(leaders);
        _mayor = mayor;
        Emit(WerewolfEvents.MayorElected, EventVisibility.Public, target: mayor, data: new()
        {
            ["votes"] = Str(votes.Count(v => v.Target == mayor)),
            ["tieBroken"] = (leaders.Count > 1).ToString(),
        });
        _clockMs += AnnouncementMs;
        if (_options.MayorFirst)
            OpenMainDebate();
        else
            StartVote();
    }

    /// <summary>A mayor who died names the next one, then the game goes on with <paramref name="next"/>.</summary>
    private void StartSuccession(int deadMayor, Action next)
    {
        Begin(Step.MayorSuccession);
        _afterSuccession = next;
        _pending.Add(Single(deadMayor, WerewolfDecisions.MayorSuccessor, WerewolfActions.Appoint, AlivePlayers().ToList()));
    }

    private void ResolveSuccession()
    {
        var appointment = Submitted(WerewolfActions.Appoint).Single();
        _mayor = appointment.Target;
        Emit(WerewolfEvents.MayorAppointed, EventVisibility.Public, actor: appointment.Actor, target: appointment.Target);
        var next = _afterSuccession!;
        _afterSuccession = null;
        next();
    }

    private void StartVote()
    {
        Begin(Step.Vote);
        foreach (var player in Voters())
            _pending.Add(Single(player, WerewolfDecisions.DayVote, WerewolfActions.Vote,
                AlivePlayers().Where(p => p != player).ToList()));
    }

    private void ResolveVote()
    {
        _clockMs += VoteMs;
        var votes = Submitted(WerewolfActions.Vote);
        foreach (var vote in votes)
            Emit(WerewolfEvents.VoteCast, EventVisibility.Public, actor: vote.Actor, target: vote.Target);

        // The mayor's vote counts double; the Crow's mark adds two votes.
        var leaders = Leaders(votes, _mayor, CrowBonus());
        if (leaders.Count == 1)
        {
            Eliminate(leaders[0], votes);
            return;
        }
        Emit(WerewolfEvents.VoteTied, EventVisibility.Public, data: new() { ["tied"] = string.Join(',', leaders) });
        if (_options.MayorFirst && _mayor is { } mayor && _alive[mayor])
        {
            // Classic rules: the mayor settles a tie.
            _tiedVotes = votes;
            Begin(Step.TieBreak);
            _pending.Add(Single(mayor, WerewolfDecisions.MayorTieBreak, WerewolfActions.Decide, leaders));
            return;
        }
        AfterVote();
    }

    private void Eliminate(int eliminated, List<GameAction> votes)
    {
        var count = votes.Where(v => v.Target == eliminated).Sum(v => v.Actor == _mayor ? 2 : 1) + (CrowBonus() == eliminated ? 2 : 0);
        if (_roles[eliminated] == WerewolfRole.Idiot && !_powersLost && _revealedIdiots.Add(eliminated))
        {
            // The village spares its idiot, who loses the right to vote.
            Emit(WerewolfEvents.IdiotRevealed, EventVisibility.Public, target: eliminated,
                data: new() { ["role"] = _roles[eliminated].ToString(), ["votes"] = Str(count) });
            AfterVote();
            return;
        }
        _alive[eliminated] = false;
        var data = RoleData(eliminated);
        data["votes"] = Str(count);
        Emit(WerewolfEvents.PlayerEliminated, EventVisibility.Public, target: eliminated, data: data);
        KilledByVillage(eliminated);
        AfterDeaths([eliminated], AfterVote);
    }

    private void ResolveTieBreak()
    {
        var choice = Submitted(WerewolfActions.Decide).Single();
        Emit(WerewolfEvents.MayorTieBroken, EventVisibility.Public, actor: choice.Actor, target: choice.Target);
        Eliminate(choice.Target!.Value, _tiedVotes);
    }

    private void AfterVote()
    {
        _clockMs += AnnouncementMs;
        _crowMark = null;

        if (_round >= _options.MaxDays)
            End(WerewolfTeams.Draw, [], $"No winner after {_options.MaxDays} days.");
        else
            StartNight();
    }

    // ---- Free discussion on a simulated clock ---------------------------------------------

    private void StartDiscussion(Step step, List<int> players, int seconds, EventVisibility visibility, IReadOnlyList<int> audience)
    {
        Begin(step);
        _participants.Clear();
        _participants.AddRange(players.Select(p => new Participant(p) { SilentFromMs = _clockMs }));
        _channelVisibility = visibility;
        _channelAudience = audience;
        _phaseStartMs = _clockMs;
        _phaseDurationMs = seconds * 1000L;
        _recentInvolvement.Clear();
        _interests.Clear();

        EmitOnChannel(WerewolfEvents.DiscussionStarted, data: new()
        {
            ["durationSeconds"] = Str(seconds),
            ["participants"] = string.Join(',', players),
        });

        if (step == Step.Discussion && _options.Veilleur)
            StartFloor();
        else
            OpenOnClock();
    }

    private void OpenOnClock()
    {
        // Only a few open the discussion; the others join a few seconds apart, having read them,
        // instead of everyone posting the same first message at once.
        if (_options.OpeningSpeakers > 0 && _participants.Count > _options.OpeningSpeakers)
        {
            var order = _participants.ToList();
            _random.Shuffle(order);
            var at = _clockMs;
            foreach (var late in order.Skip(_options.OpeningSpeakers))
            {
                at += _random.NextInt(3_000, 8_000);
                late.Activity = Activity.Sleeping;
                late.At = at;
            }
        }
        RequestDecisions();
    }

    private void RequestDecisions()
    {
        var kind = _step switch
        {
            Step.WolfChat => WerewolfDecisions.WolfChat,
            Step.Campaign => WerewolfDecisions.MayorCampaign,
            _ => WerewolfDecisions.DayDiscussion,
        };
        var clock = new PhaseClock(_clockMs - _phaseStartMs, _phaseDurationMs);
        foreach (var participant in _participants.Where(p => p.Activity == Activity.Deciding))
        {
            participant.Missed = false;
            _pending.Add(new DecisionRequest(participant.Player, kind,
            [
                new ActionOption(WerewolfActions.Speak, NoTargets, TextRequirement.Required),
                _options.TimedWait
                    ? new ActionOption(WerewolfActions.Wait, NoTargets, Amount: new IntRange(1, _options.MaxWaitSeconds))
                    : new ActionOption(WerewolfActions.Wait, NoTargets),
                new ActionOption(WerewolfActions.Ready, NoTargets, TextRequirement.Optional),
            ], clock));
        }
    }

    private void ResolveDiscussionDecisions()
    {
        foreach (var action in _submitted.Values.OrderBy(a => a.Actor))
        {
            var participant = _participants.Single(p => p.Player == action.Actor);
            if (_options.Involvement && action.Involvement is { } involvement)
                RecordInvolvement(action.Actor, involvement);
            if (_options.Interest)
                RecordInterest(action);
            // Asked but not speaking: half of the silence is forgiven, or they would be asked again after every message.
            if (action.Kind != WerewolfActions.Speak && string.IsNullOrWhiteSpace(action.Text))
                participant.SilentFromMs += (_clockMs - participant.SilentFromMs) / 2;
            switch (action.Kind)
            {
                case WerewolfActions.Speak:
                    if (participant.Ready)
                    {
                        participant.Ready = false;
                        EmitOnChannel(WerewolfEvents.PlayerUnready, actor: participant.Player);
                    }
                    StartTyping(participant, action.Text!);
                    break;

                case WerewolfActions.Ready:
                    if (!participant.Ready)
                    {
                        participant.Ready = true;
                        EmitOnChannel(WerewolfEvents.PlayerReady, actor: participant.Player);
                    }
                    if (string.IsNullOrWhiteSpace(action.Text))
                        participant.Activity = Activity.Listening;
                    else
                        StartTyping(participant, action.Text);
                    break;

                default: // wait
                    if (_options.TimedWait && action.Amount is { } seconds)
                    {
                        participant.Activity = Activity.Sleeping;
                        participant.At = _clockMs + seconds * 1000L;
                    }
                    else
                    {
                        participant.Activity = Activity.Listening;
                    }
                    break;
            }
        }

        _pending.Clear();
        _submitted.Clear();
        AdvanceDiscussion();
    }

    private void StartTyping(Participant participant, string text, int? msPerChar = null)
    {
        participant.Draft = Clip(text);
        participant.Activity = Activity.Typing;
        participant.At = _clockMs + _options.TypingBaseMs + (long)participant.Draft.Length * (msPerChar ?? _options.TypingMsPerChar);
    }

    /// <summary>Moves the virtual clock to the next thing that happens, until someone must decide.</summary>
    private void AdvanceDiscussion()
    {
        var endMs = _phaseStartMs + _phaseDurationMs;
        while (true)
        {
            if (_participants.All(p => p.Ready && p.Activity != Activity.Typing))
            {
                EndDiscussion("all_ready");
                return;
            }

            var upcoming = _participants.Where(p => p.Activity is Activity.Typing or Activity.Sleeping).ToList();
            if (upcoming.Count == 0 && _participants.Where(p => p.Missed && p.Activity == Activity.Listening).ToList() is { Count: > 0 } missed)
            {
                // Before silence settles, those skipped by WakePerMessage get their turn.
                foreach (var participant in missed)
                    participant.Activity = Activity.Deciding;
                RequestDecisions();
                return;
            }
            if (upcoming.Count == 0)
            {
                // Everyone listens and nobody speaks: silence settles.
                EndDiscussion("silence");
                return;
            }

            var next = upcoming.Min(p => p.At);
            if (next > endMs)
            {
                EndOnTime(endMs);
                return;
            }

            _clockMs = next;

            // Messages finished at the same instant appear in a random order, not by seat.
            var publishers = _participants.Where(p => p.Activity == Activity.Typing && p.At == next).ToList();
            _random.Shuffle(publishers);
            foreach (var publisher in publishers)
            {
                var type = _step == Step.WolfChat ? WerewolfEvents.WolfMessage : WerewolfEvents.Speech;
                EmitOnChannel(type, actor: publisher.Player, text: publisher.Draft);
                publisher.LastText = publisher.Draft;
                publisher.LastSpokeMs = next;
                publisher.SilentFromMs = next;
                ForgetInterestIn(publisher.Player);
                // The declared involvement was for the message just published: it is spent too.
                if (_options.Interest)
                    _involvement[publisher.Player] = 0.5;
                publisher.Draft = null;
                publisher.Activity = Activity.Listening;
            }

            if (next >= endMs)
            {
                EndOnTime(endMs);
                return;
            }

            // Last words of players who are all ready close the discussion instead of waking everyone.
            if (_participants.All(p => p.Ready && p.Activity != Activity.Typing))
            {
                EndDiscussion("all_ready");
                return;
            }

            var authors = publishers.Select(p => p.Player).ToList();
            var listeners = new List<Participant>();
            foreach (var participant in _participants)
            {
                var wakesUp = participant.Activity switch
                {
                    Activity.Sleeping => participant.At == next,
                    Activity.Listening when participant.Ready && _options.ReadyListensForName =>
                        publishers.Any(p => p.Player != participant.Player && Names(p.LastText, participant.Player)),
                    Activity.Listening => authors.Any(a => a != participant.Player),
                    _ => false,
                };
                if (!wakesUp)
                    continue;
                if (participant.Activity == Activity.Listening && (_options.WakePerMessage > 0 || _options.Involvement))
                    listeners.Add(participant);
                else if (participant.Activity == Activity.Listening)
                    StartReading(participant, publishers);
                else
                    participant.Activity = Activity.Deciding;
            }

            if (listeners.Count > 0 && _options.Involvement)
            {
                WakeByInvolvement(listeners, publishers);
            }
            else if (listeners.Count > 0)
            {
                // The players the message names answer first, then those silent for the longest.
                _random.Shuffle(listeners);
                var ranked = listeners
                    .OrderByDescending(l => publishers.Any(p => p.Player != l.Player && Names(p.LastText, l.Player)))
                    .ThenBy(l => l.LastSpokeMs)
                    .ToList();
                foreach (var woken in ranked.Take(_options.WakePerMessage))
                    StartReading(woken, publishers);
                foreach (var skipped in ranked.Skip(_options.WakePerMessage))
                    skipped.Missed = true;
            }

            if (_participants.Any(p => p.Activity == Activity.Deciding))
            {
                RequestDecisions();
                return;
            }
        }
    }

    /// <summary>
    /// Stores a declared involvement. A player who keeps scoring away from 0.5 is corrected a
    /// little: a tenth of each corrected score's distance to 0.5 adds up, within ±0.2.
    /// </summary>
    private void RecordInvolvement(int player, double declared)
    {
        var corrected = Math.Round(Math.Clamp(declared - _involvementCorrection[player], 0, 1), 3);
        _involvementCorrection[player] = Math.Round(Math.Clamp(_involvementCorrection[player] + (corrected - 0.5) / 10, -0.2, 0.2), 3);
        _involvement[player] = corrected;
        _involvedAtMs[player] = _clockMs;
        _recentInvolvement.Add(corrected);
        if (_recentInvolvement.Count > RecentInvolvementCount)
            _recentInvolvement.RemoveAt(0);
    }

    /// <summary>Involvement fading linearly back to 0.5 over two minutes.</summary>
    private double CurrentInvolvement(int player)
    {
        var fade = Math.Max(0, 1 - (_clockMs - _involvedAtMs[player]) / (double)InvolvementFadeMs);
        return 0.5 + (_involvement[player] - 0.5) * fade;
    }

    /// <summary>Whom a player wants to hear from; each answer replaces the previous one.</summary>
    private void RecordInterest(GameAction action) =>
        _interests[action.Actor] = ((action.Interest ?? [])
            .Where(i => i.Player != action.Actor && _participants.Any(p => p.Player == i.Player) && double.IsFinite(i.Score))
            .DistinctBy(i => i.Player)
            .Take(MaxInterests)
            .ToList(), _clockMs);

    /// <summary>A player who has just spoken has satisfied the interest in them.</summary>
    private void ForgetInterestIn(int player)
    {
        foreach (var (source, (wanted, atMs)) in _interests.ToList())
            _interests[source] = (wanted.Where(i => i.Player != player).ToList(), atMs);
    }

    /// <summary>Interest received from all the others, each fading to 0 over two minutes; at most 1 in total.</summary>
    private double InterestIn(int player) => Math.Min(1, _interests.OrderBy(i => i.Key).Sum(i =>
        i.Value.Wanted.Where(w => w.Player == player).Sum(w => Math.Clamp(w.Score, 0, 1))
        * Math.Max(0, 1 - (_clockMs - i.Value.AtMs) / (double)InvolvementFadeMs)));

    /// <summary>
    /// Weight of a player's silence: 1 after a minute. With RisingSilence it keeps growing, faster
    /// and faster (2.8 after two minutes, 5.2 after three), beyond what the other criteria can add up to.
    /// </summary>
    private double SilenceWeight(Participant listener)
    {
        if (!_options.RisingSilence)
            return Math.Min(1, (_clockMs - (listener.LastSpokeMs < 0 ? _phaseStartMs : listener.LastSpokeMs)) / 60_000.0);
        var minutes = (_clockMs - listener.SilentFromMs) / 60_000.0;
        return minutes * Math.Sqrt(minutes); // Sqrt rather than Pow: exact on every platform, for replays.
    }

    /// <summary>
    /// The players the messages name are always asked. Among the others, 1 or 2 are asked (2
    /// with a probability equal to the recent average involvement), by silence (see
    /// <see cref="SilenceWeight"/>) plus involvement and the others' interest, with a small random part; the rest are asked before silence.
    /// With RisingSilence, a player silent for 90 seconds is asked even beyond that number.
    /// </summary>
    private void WakeByInvolvement(List<Participant> listeners, IReadOnlyList<Participant> publishers)
    {
        var others = new List<Participant>();
        var namedCount = 0;
        foreach (var listener in listeners)
        {
            if (publishers.Any(p => p.Player != listener.Player && Names(p.LastText, listener.Player)))
            {
                StartReading(listener, publishers);
                namedCount++;
            }
            else
                others.Add(listener);
        }
        if (others.Count == 0)
            return;

        var average = _recentInvolvement.Count > 0 ? _recentInvolvement.Sum() / _recentInvolvement.Count : 0.5;
        var chanceOfTwo = _options.InvolvementStrict ? Math.Clamp((average - 0.5) * 2, 0, 1) : average;
        var count = _random.NextDouble() < chanceOfTwo ? 2 : 1;
        if (_options.InvolvementStrict)
            count = Math.Max(0, count - namedCount);
        var ranked = others
            .Select(l =>
            {
                var score = SilenceWeight(l) + CurrentInvolvement(l.Player) + InterestWeight * InterestIn(l.Player) + _random.NextDouble() * 0.1;
                return (Listener: l, Score: score);
            })
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Listener.Player)
            .Select(x => x.Listener)
            .ToList();
        var chosen = ranked.Take(count).ToList();
        if (_options.RisingSilence)
        {
            // Two players naming each other must not keep the others out of the debate.
            var overdue = ranked.Where(l => _clockMs - l.SilentFromMs >= OverdueSilenceMs).ToList();
            if (overdue.Count > 0 && !overdue.Any(chosen.Contains))
                chosen.Add(overdue.MinBy(l => l.SilentFromMs)!);
        }
        foreach (var woken in chosen)
            StartReading(woken, publishers);
        foreach (var skipped in ranked.Except(chosen))
            skipped.Missed = true;
    }

    /// <summary>
    /// A listener woken by messages reads them before being asked: they sleep for the reading
    /// time, then decide. Without reading time (default) they decide at once.
    /// </summary>
    private void StartReading(Participant reader, IReadOnlyList<Participant> publishers)
    {
        var chars = publishers.Where(p => p.Player != reader.Player).Sum(p => p.LastText?.Length ?? 0);
        var readingMs = _options.ReadingBaseMs + (long)chars * _options.ReadingMsPerChar;
        if (readingMs <= 0)
        {
            reader.Activity = Activity.Deciding;
            return;
        }
        reader.Activity = Activity.Sleeping;
        reader.At = _clockMs + readingMs;
    }

    private void EndOnTime(long endMs)
    {
        _clockMs = endMs;
        foreach (var typist in _participants.Where(p => p.Activity == Activity.Typing))
            Emit(WerewolfEvents.MessageInterrupted, EventVisibility.Omniscient, actor: typist.Player, text: typist.Draft);
        EndDiscussion("time_up");
    }

    private void EndDiscussion(string reason)
    {
        EmitOnChannel(WerewolfEvents.DiscussionEnded, data: new()
        {
            ["reason"] = reason,
            ["elapsedSeconds"] = ((_clockMs - _phaseStartMs) / 1000.0).ToString("0.###", CultureInfo.InvariantCulture),
        });
        _participants.Clear();
        _floorLed = false;

        if (_step == Step.WolfChat) StartNightActions();
        else if (_step == Step.Campaign) StartMayorVote(_candidates);
        else StartDayVotes();
    }

    private void EmitOnChannel(string type, int? actor = null, string? text = null, Dictionary<string, string>? data = null) =>
        Emit(type, _channelVisibility, _channelAudience, actor, text: text, data: data);

    // ---- Steps ----------------------------------------------------------------------------

    private static DecisionRequest Single(int player, string decision, string action, IReadOnlyList<int> targets) =>
        new(player, decision, [new ActionOption(action, targets)]);

    private void Begin(Step step)
    {
        _pending.Clear();
        _submitted.Clear();
        _step = step;
    }

    private List<GameAction> Submitted(string kind) =>
        _submitted.Values.Where(a => a.Kind == kind).OrderBy(a => a.Actor).ToList();

    /// <param name="doubleVoter">A player whose vote counts twice (the mayor), if any.</param>
    /// <param name="marked">A player with two extra votes against them (the Crow's mark), if any.</param>
    private static List<int> Leaders(IEnumerable<GameAction> votes, int? doubleVoter = null, int? marked = null)
    {
        var tally = votes.GroupBy(v => v.Target!.Value)
            .Select(g => (Target: g.Key, Count: g.Sum(v => v.Actor == doubleVoter ? 2 : 1))).ToList();
        if (marked is { } m)
        {
            var i = tally.FindIndex(t => t.Target == m);
            if (i < 0) tally.Add((m, 2));
            else tally[i] = (m, tally[i].Count + 2);
        }
        var max = tally.Max(t => t.Count);
        return tally.Where(t => t.Count == max).Select(t => t.Target).Order().ToList();
    }

    // ---- End ------------------------------------------------------------------------------

    private bool CheckWin()
    {
        // A werewolf and a villager in love win together once they are the last two.
        if (_lovers is var (a, b) && _alive[a] && _alive[b] && AlivePlayers().Count() == 2
            && WerewolfTeams.TeamOf(_roles[a]) != WerewolfTeams.TeamOf(_roles[b]))
        {
            End(WerewolfTeams.Lovers, [a, b], "The lovers are the last ones alive.");
            return true;
        }
        var wolves = AliveWolves().Count;
        var others = AlivePlayers().Count() - wolves;
        if (wolves == 0)
            End(WerewolfTeams.Village, PlayersOfTeam(WerewolfTeams.Village), "All werewolves were eliminated.");
        else if (wolves >= others)
            End(WerewolfTeams.Werewolves, PlayersOfTeam(WerewolfTeams.Werewolves), "Werewolves equal or outnumber the village.");
        return Result is not null;
    }

    private void End(string outcome, IReadOnlyList<int> winners, string reason)
    {
        Begin(Step.Over);
        _phase = WerewolfPhases.End;
        Result = new GameResult(outcome, winners, reason);
        Emit(WerewolfEvents.GameEnded, EventVisibility.Public, text: reason, data: new()
        {
            ["outcome"] = outcome,
            ["winners"] = string.Join(',', winners),
            ["roles"] = string.Join(',', _roles.Select((r, p) => $"{p}:{r}")),
        });
    }

    // ---- Helpers --------------------------------------------------------------------------

    private IEnumerable<int> AlivePlayers() => Enumerable.Range(0, _roles.Length).Where(p => _alive[p]);

    /// <summary>Living players who may vote: a revealed idiot no longer does.</summary>
    private IEnumerable<int> Voters() => AlivePlayers().Where(p => !_revealedIdiots.Contains(p));

    private List<int> AliveWolves() => AlivePlayers().Where(p => _roles[p] == WerewolfRole.Werewolf).ToList();

    private IEnumerable<int> PlayersWith(WerewolfRole role) => Enumerable.Range(0, _roles.Length).Where(p => _roles[p] == role);

    private List<int> PlayersOfTeam(string team) =>
        Enumerable.Range(0, _roles.Length).Where(p => WerewolfTeams.TeamOf(_roles[p]) == team).ToList();

    private Dictionary<string, string> RoleData(int player) =>
        _options.RevealRoleOnDeath ? new() { ["role"] = _roles[player].ToString() } : [];

    private string Clip(string text)
    {
        var trimmed = text.Trim();
        return trimmed.Length <= _options.MaxSpeechLength ? trimmed : trimmed[.._options.MaxSpeechLength];
    }

    private static string Str(int value) => value.ToString(CultureInfo.InvariantCulture);

    private void Emit(
        string type,
        EventVisibility visibility,
        IReadOnlyList<int>? audience = null,
        int? actor = null,
        int? target = null,
        string? text = null,
        Dictionary<string, string>? data = null)
    {
        _events.Add(new GameEvent(
            _events.Count, _round, _phase, type, visibility, audience ?? Everyone, actor, target, text,
            data is { Count: > 0 } ? data : null, _clockMs));
    }
}
