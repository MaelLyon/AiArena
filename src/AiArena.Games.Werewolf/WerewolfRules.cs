using System.Globalization;
using AiArena.Core.Games;
using AiArena.Core.Randomness;

namespace AiArena.Games.Werewolf;

public enum WerewolfRole
{
    Villager,
    Werewolf,
    Seer,
    Doctor,

    // Optional roles; appended so stored values keep their meaning.
    Witch,
    Hunter,
    Cupid,
    LittleGirl,
    Elder,
    Idiot,
    Crow,
    Fox,
}

public static class WerewolfTeams
{
    public const string Village = "Village";
    public const string Werewolves = "Werewolves";
    public const string Draw = "Draw";

    /// <summary>A werewolf and a villager in love, alone alive at the end.</summary>
    public const string Lovers = "Lovers";

    public static string TeamOf(WerewolfRole role) => role == WerewolfRole.Werewolf ? Werewolves : Village;
}

/// <summary>Decision kinds: what the engine is asking for.</summary>
public static class WerewolfDecisions
{
    public const string WolfChat = "wolf_chat";
    public const string WolfKill = "wolf_kill";
    public const string SeerInspect = "seer_inspect";
    public const string DoctorProtect = "doctor_protect";
    public const string DayDiscussion = "day_discussion";
    public const string DayVote = "day_vote";

    /// <summary>Asked to the arbiter, not to a player: who wants to speak.</summary>
    public const string Floor = "floor";
    public const string MayorVote = "mayor_vote";

    /// <summary>Asked to a mayor who just died: who takes over.</summary>
    public const string MayorSuccessor = "mayor_successor";

    /// <summary>Day 1, before the debate: stand for mayor with a short speech, or not.</summary>
    public const string MayorCandidacy = "mayor_candidacy";

    /// <summary>The candidates' short debate before the election.</summary>
    public const string MayorCampaign = "mayor_campaign";

    /// <summary>Asked to the mayor when the elimination vote is tied: who is eliminated.</summary>
    public const string MayorTieBreak = "mayor_tie_break";

    /// <summary>Cupid, first night: the first lover, then the second.</summary>
    public const string CupidFirst = "cupid_first";
    public const string CupidSecond = "cupid_second";

    /// <summary>Little girl, each night: spy on the werewolves' chat or sleep.</summary>
    public const string LittleGirlSpy = "little_girl_spy";

    /// <summary>Witch, each night after the attack: heal the victim, poison someone, or nothing.</summary>
    public const string WitchPotion = "witch_potion";

    /// <summary>A hunter who just died takes someone with them.</summary>
    public const string HunterShot = "hunter_shot";

    /// <summary>Crow, each night: mark a player who starts the next vote with two votes against them, or nobody.</summary>
    public const string CrowMark = "crow_mark";

    /// <summary>Fox, each night while their nose works: sniff a player and their two living neighbours.</summary>
    public const string FoxSniff = "fox_sniff";
}

/// <summary>How a message speaks of a player.</summary>
public static class MentionTones
{
    public const string Accuse = "accuse";
    public const string Question = "question";
    public const string Defend = "defend";
    public const string Mention = "mention";

    public static readonly IReadOnlyList<string> All = [Accuse, Question, Defend, Mention];
}

/// <summary>Action kinds: the moves agents answer with.</summary>
public static class WerewolfActions
{
    /// <summary>Type a message; it appears after its simulated typing time. Cancels a previous "ready".</summary>
    public const string Speak = "speak";

    /// <summary>Stay silent: for Amount seconds, or until someone else's next message when no Amount is given.</summary>
    public const string Wait = "wait";

    /// <summary>Ask to end the discussion, optionally with a last message.</summary>
    public const string Ready = "ready";

    public const string Kill = "kill";
    public const string Inspect = "inspect";
    public const string Protect = "protect";
    public const string Vote = "vote";
    public const string Elect = "elect";
    public const string Appoint = "appoint";
    public const string Link = "link";
    public const string Spy = "spy";
    public const string Heal = "heal";
    public const string Poison = "poison";
    public const string Shoot = "shoot";
    public const string Run = "run";
    public const string Decide = "decide";
    public const string Mark = "mark";
    public const string Sniff = "sniff";
}

public static class WerewolfPhases
{
    public const string Setup = "setup";
    public const string Night = "night";
    public const string Day = "day";
    public const string End = "end";
}

public static class WerewolfEvents
{
    public const string GameStarted = "game_started";
    public const string RoleAssigned = "role_assigned";
    public const string WolvesRevealed = "wolves_revealed";
    public const string NightStarted = "night_started";
    public const string DiscussionStarted = "discussion_started";
    public const string PlayerReady = "player_ready";
    public const string PlayerUnready = "player_unready";
    public const string DiscussionEnded = "discussion_ended";

    /// <summary>Spectator-only: a message still being typed when the discussion closed.</summary>
    public const string MessageInterrupted = "message_interrupted";
    public const string WolfMessage = "wolf_message";
    public const string WolfVote = "wolf_vote";
    public const string WolvesChoseVictim = "wolves_chose_victim";
    public const string SeerResult = "seer_result";
    public const string DoctorProtected = "doctor_protected";
    public const string DayStarted = "day_started";
    public const string PlayerKilled = "player_killed";
    public const string NoDeath = "no_death";
    public const string Speech = "speech";
    public const string VoteCast = "vote_cast";
    public const string PlayerEliminated = "player_eliminated";
    public const string VoteTied = "vote_tied";
    public const string MayorVoteCast = "mayor_vote_cast";
    public const string MayorElected = "mayor_elected";

    /// <summary>A player stands for mayor: text the campaign speech.</summary>
    public const string MayorCandidate = "mayor_candidate";

    /// <summary>The mayor breaks a tied elimination vote: actor the mayor, target the player chosen.</summary>
    public const string MayorTieBroken = "mayor_tie_broken";

    /// <summary>A dying mayor hands the office over: actor the old mayor, target the new one.</summary>
    public const string MayorAppointed = "mayor_appointed";

    /// <summary>Restricted to Cupid and the lovers: data "lovers" = "a,b".</summary>
    public const string LoversLinked = "lovers_linked";

    /// <summary>A lover dies of grief: target the lover.</summary>
    public const string LoverDied = "lover_died";

    /// <summary>The little girl spies on tonight's chat (restricted to her).</summary>
    public const string LittleGirlSpied = "little_girl_spied";

    /// <summary>The werewolves notice the little girl spying (restricted to the werewolves).</summary>
    public const string LittleGirlSpotted = "little_girl_spotted";

    /// <summary>Restricted to the witch: who the werewolves attack tonight.</summary>
    public const string WitchSawVictim = "witch_saw_victim";
    public const string WitchHealed = "witch_healed";
    public const string WitchPoisoned = "witch_poisoned";

    /// <summary>A dying hunter shoots: actor the hunter, target the player shot.</summary>
    public const string HunterShot = "hunter_shot";

    /// <summary>The werewolves attacked the Elder, who survives this once (restricted to the Elder).</summary>
    public const string ElderResisted = "elder_resisted";

    /// <summary>The village killed the Elder: every villager loses their power. Actor the Elder.</summary>
    public const string PowersLost = "powers_lost";

    /// <summary>The village voted out the Idiot: revealed, they live on but no longer vote. Target the Idiot.</summary>
    public const string IdiotRevealed = "idiot_revealed";

    /// <summary>At daybreak: the Crow's mark, two votes against the target in today's vote.</summary>
    public const string CrowMarked = "crow_marked";

    /// <summary>Restricted to the Fox: data "found" (a werewolf among "players") and "players" = "a,b,c".</summary>
    public const string FoxResult = "fox_result";
    public const string GameEnded = "game_ended";
}

/// <summary>Rule variants, read from <see cref="GameConfiguration.Options"/>.</summary>
public sealed record WerewolfOptions(
    int Werewolves,
    bool Seer,
    bool Doctor,
    int DiscussionSeconds,
    int WolfChatSeconds,
    int TypingBaseMs,
    int TypingMsPerChar,
    int MaxWaitSeconds,
    int MaxSpeechLength,
    int MaxDays,
    bool RevealRoleOnDeath,
    bool ReadyListensForName = false,
    int OpeningSpeakers = 0,
    int WakePerMessage = 0,
    bool Mayor = false,
    bool Witch = false,
    bool Hunter = false,
    bool Cupid = false,
    bool LittleGirl = false,
    bool LittleGirlNeedsPack = false,
    int ReadingBaseMs = 0,
    int ReadingMsPerChar = 0,
    bool Involvement = false,
    bool InvolvementStrict = false,
    bool MayorFirst = false,
    int MayorCampaignSeconds = 45,
    bool TimedWait = true,
    bool Elder = false,
    bool Idiot = false,
    bool Crow = false,
    bool Fox = false,
    bool Interest = false,
    bool RisingSilence = false,
    bool Veilleur = false,
    int VeilleurTypingMsPerChar = 0,
    int VeilleurClosingMs = 0)
{
    public const string WerewolvesKey = "werewolves";
    public const string SeerKey = "seer";
    public const string DoctorKey = "doctor";
    public const string DiscussionSecondsKey = "discussionSeconds";
    public const string WolfChatSecondsKey = "wolfChatSeconds";
    public const string TypingBaseMsKey = "typingBaseMs";
    public const string TypingMsPerCharKey = "typingMsPerChar";
    public const string MaxWaitSecondsKey = "maxWaitSeconds";
    public const string MaxSpeechLengthKey = "maxSpeechLength";
    public const string MaxDaysKey = "maxDays";
    public const string RevealRoleOnDeathKey = "revealRoleOnDeath";

    /// <summary>
    /// "true": a player who is ready is woken only by a message that names them, so players who
    /// are all ready end the discussion instead of answering each other's last words. Off by
    /// default: matches played before this rule must replay identically.
    /// </summary>
    public const string ReadyListensForNameKey = "readyListensForName";

    /// <summary>
    /// Players asked when a discussion opens; the others arrive a few seconds apart, having
    /// read what was said. 0 (default): everyone at once.
    /// </summary>
    public const string OpeningSpeakersKey = "openingSpeakers";

    /// <summary>
    /// Listeners woken by a message: the players it names first, then those silent for the
    /// longest. The others are asked before the discussion could end in silence. 0 (default):
    /// every listener.
    /// </summary>
    public const string WakePerMessageKey = "wakePerMessage";

    /// <summary>
    /// "true": the village elects a mayor on the first day, before the vote. The mayor's vote
    /// counts double, and a dying mayor appoints a successor.
    /// </summary>
    public const string MayorKey = "mayor";

    /// <summary>"true": a Witch, with a life potion and a death potion, each usable once.</summary>
    public const string WitchKey = "witch";

    /// <summary>"true": a Hunter, who shoots a player of their choice when they die.</summary>
    public const string HunterKey = "hunter";

    /// <summary>"true": Cupid links two lovers on the first night; when one dies, so does the other.</summary>
    public const string CupidKey = "cupid";

    /// <summary>"true": a Little girl, who may spy on the werewolves' chat at the risk of being noticed.</summary>
    public const string LittleGirlKey = "littleGirl";

    /// <summary>
    /// "true": the Little girl is only drawn with at least two werewolves, since a lone werewolf
    /// has no chat to spy on. Off by default so earlier matches keep their roles.
    /// </summary>
    public const string LittleGirlNeedsPackKey = "littleGirlNeedsPack";

    /// <summary>
    /// Reading time before a player woken by a message is asked: base plus per character of the
    /// messages read. Spreads replies out instead of everyone answering at once. 0 (default): none.
    /// </summary>
    public const string ReadingBaseMsKey = "readingBaseMs";
    public const string ReadingMsPerCharKey = "readingMsPerChar";

    /// <summary>
    /// "true": players give an involvement score (0 to 1) with each discussion answer. After a
    /// message, the players it names are always asked; among the other listeners, 1 or 2 are
    /// asked (2 with a probability equal to the recent average involvement), those who have been
    /// silent longest and are most involved first. Scores fade to 0.5 over two minutes, and a
    /// player who keeps scoring high (or low) is gently corrected.
    /// </summary>
    public const string InvolvementKey = "involvement";

    /// <summary>
    /// "true", with <see cref="InvolvementKey"/>: the named players count within the 1 or 2 asked,
    /// and 2 are asked only above 0.5 average involvement (probability (average - 0.5) x 2).
    /// </summary>
    public const string InvolvementStrictKey = "involvementStrict";

    /// <summary>
    /// "true", with <see cref="InvolvementKey"/>: with each discussion answer, players may name up
    /// to two others they want to hear from, with a score (0 to 1). The scores a player receives
    /// raise their priority, until they speak or two minutes have passed. Speaking also brings a
    /// player's own involvement back to 0.5.
    /// </summary>
    public const string InterestKey = "interest";

    /// <summary>
    /// "true", with <see cref="InvolvementKey"/>: silence weighs more and more instead of counting
    /// up to one minute only, so a player silent for long goes before everyone else. Declining to
    /// speak when asked halves the silence counted, to let the others be asked too. After 90
    /// seconds of silence a player is asked even when named players took every turn.
    /// </summary>
    public const string RisingSilenceKey = "risingSilence";

    /// <summary>
    /// "true": in the day debate one player speaks at a time, chosen by the Veilleur, a small
    /// network that measures who wants to speak (signals.json, deploy/veilleur). They may pass.
    /// Without an answer from it, the debate runs as if this were off.
    /// </summary>
    public const string VeilleurKey = "veilleur";

    /// <summary>
    /// Typing time per character while the Veilleur leads the debate; by default the same as
    /// <see cref="TypingMsPerCharKey"/>. Shorter, since nobody writes while another player speaks.
    /// </summary>
    public const string VeilleurTypingMsPerCharKey = "veilleurTypingMsPerChar";

    /// <summary>
    /// Time left in the debate under which the Veilleur gives the floor to nobody, since a message
    /// could not be typed anymore: the vote starts at once. 0 by default, as in older matches.
    /// </summary>
    public const string VeilleurClosingMsKey = "veilleurClosingMs";

    /// <summary>
    /// "true", with <see cref="MayorKey"/>: as in the classic rules, the mayor is elected at the
    /// start of day 1, before the debate: volunteers stand with a short speech, the candidates
    /// debate for <see cref="MayorCampaignSecondsKey"/> seconds, then everyone votes for one of
    /// them. The mayor also breaks ties in the elimination vote.
    /// </summary>
    public const string MayorFirstKey = "mayorFirst";
    public const string MayorCampaignSecondsKey = "mayorCampaignSeconds";

    /// <summary>
    /// "false": discussions offer no "wait N seconds", only speak, listen and ready, so a
    /// discussion where nobody has anything left to say falls silent and moves on to the vote
    /// instead of running down the clock.
    /// </summary>
    public const string TimedWaitKey = "timedWait";

    /// <summary>"true": an Elder, who survives the werewolves' first attack; if the village kills them, villagers lose their powers.</summary>
    public const string ElderKey = "elder";

    /// <summary>"true": a Village idiot; voted out, they are revealed and survive, but no longer vote.</summary>
    public const string IdiotKey = "idiot";

    /// <summary>"true": a Crow, who each night may give a player two votes against them in the next vote.</summary>
    public const string CrowKey = "crow";

    /// <summary>"true": a Fox, who each night sniffs three neighbours for a werewolf, and loses their nose when there is none.</summary>
    public const string FoxKey = "fox";

    /// <summary>Chance that the werewolves notice the little girl when she spies.</summary>
    public const double LittleGirlSpottedChance = 0.3;

    public static WerewolfOptions From(GameConfiguration configuration)
    {
        var players = configuration.PlayerCount;
        var options = new WerewolfOptions(
            Werewolves: Int(configuration, WerewolvesKey, Math.Max(1, players / 4)),
            Seer: Bool(configuration, SeerKey, true),
            Doctor: Bool(configuration, DoctorKey, players >= 6),
            DiscussionSeconds: Int(configuration, DiscussionSecondsKey, 240),
            WolfChatSeconds: Int(configuration, WolfChatSecondsKey, 60),
            TypingBaseMs: Int(configuration, TypingBaseMsKey, 1_000),
            TypingMsPerChar: Int(configuration, TypingMsPerCharKey, 50),
            MaxWaitSeconds: Int(configuration, MaxWaitSecondsKey, 60),
            MaxSpeechLength: Int(configuration, MaxSpeechLengthKey, 600),
            MaxDays: Int(configuration, MaxDaysKey, players),
            RevealRoleOnDeath: Bool(configuration, RevealRoleOnDeathKey, true),
            ReadyListensForName: Bool(configuration, ReadyListensForNameKey, false),
            OpeningSpeakers: Int(configuration, OpeningSpeakersKey, 0),
            WakePerMessage: Int(configuration, WakePerMessageKey, 0),
            Mayor: Bool(configuration, MayorKey, false),
            Witch: Bool(configuration, WitchKey, false),
            Hunter: Bool(configuration, HunterKey, false),
            Cupid: Bool(configuration, CupidKey, false),
            LittleGirl: Bool(configuration, LittleGirlKey, false),
            LittleGirlNeedsPack: Bool(configuration, LittleGirlNeedsPackKey, false),
            ReadingBaseMs: Int(configuration, ReadingBaseMsKey, 0),
            ReadingMsPerChar: Int(configuration, ReadingMsPerCharKey, 0),
            Involvement: Bool(configuration, InvolvementKey, false),
            InvolvementStrict: Bool(configuration, InvolvementStrictKey, false),
            MayorFirst: Bool(configuration, MayorFirstKey, false),
            MayorCampaignSeconds: Int(configuration, MayorCampaignSecondsKey, 45),
            TimedWait: Bool(configuration, TimedWaitKey, true),
            Elder: Bool(configuration, ElderKey, false),
            Idiot: Bool(configuration, IdiotKey, false),
            Crow: Bool(configuration, CrowKey, false),
            Fox: Bool(configuration, FoxKey, false),
            Interest: Bool(configuration, InterestKey, false),
            RisingSilence: Bool(configuration, RisingSilenceKey, false),
            Veilleur: Bool(configuration, VeilleurKey, false),
            VeilleurTypingMsPerChar: Int(configuration, VeilleurTypingMsPerCharKey, Int(configuration, TypingMsPerCharKey, 50)),
            VeilleurClosingMs: Int(configuration, VeilleurClosingMsKey, 0));
        options = FitOptionalRoles(options, configuration);

        var specials = options.Werewolves + new[] { options.Seer, options.Doctor, options.Witch, options.Hunter, options.Cupid, options.LittleGirl,
            options.Elder, options.Idiot, options.Crow, options.Fox }.Count(b => b);
        if (options.Werewolves < 1)
            throw new ArgumentException("At least one werewolf is required.");
        if (specials > players)
            throw new ArgumentException($"{specials} special roles do not fit in {players} players.");
        if (options.Werewolves * 2 >= players)
            throw new ArgumentException("Werewolves must start as a strict minority.");
        if (options.OpeningSpeakers < 0 || options.WakePerMessage < 0 || options.ReadingBaseMs < 0 || options.ReadingMsPerChar < 0)
            throw new ArgumentException("Invalid opening speakers or wake per message.");
        if (options.DiscussionSeconds < 0 || options.WolfChatSeconds < 0 || options.MaxSpeechLength < 1 || options.MaxDays < 1)
            throw new ArgumentException("Invalid discussion, speech or day limits.");
        // A message must always take some time, otherwise a discussion could never advance.
        if (options.TypingBaseMs < 1 || options.TypingMsPerChar < 0 || options.VeilleurTypingMsPerChar < 0 || options.VeilleurClosingMs < 0 || options.MaxWaitSeconds < 1)
            throw new ArgumentException("Invalid typing or wait settings.");
        return options;
    }

    /// <summary>
    /// Optional roles (Witch, Hunter, Cupid, Little girl, Elder, Idiot, Crow, Fox) are wishes: when they do not all fit
    /// with at least one villager, the match seed draws those that play, so matches vary and a
    /// replay gets the same ones.
    /// </summary>
    private static WerewolfOptions FitOptionalRoles(WerewolfOptions o, GameConfiguration configuration)
    {
        var wished = new List<string>();
        if (o.Witch) wished.Add(WitchKey);
        if (o.Hunter) wished.Add(HunterKey);
        if (o.Cupid) wished.Add(CupidKey);
        if (o.LittleGirl && !(o.LittleGirlNeedsPack && o.Werewolves < 2)) wished.Add(LittleGirlKey);
        if (o.Elder) wished.Add(ElderKey);
        if (o.Idiot) wished.Add(IdiotKey);
        if (o.Crow) wished.Add(CrowKey);
        if (o.Fox) wished.Add(FoxKey);
        var room = configuration.PlayerCount - o.Werewolves - (o.Seer ? 1 : 0) - (o.Doctor ? 1 : 0) - 1;
        if (wished.Count <= room)
            return o with { LittleGirl = wished.Contains(LittleGirlKey) };

        new DeterministicRandom(DeterministicRandom.Derive(configuration.Seed, 0x201E5)).Shuffle(wished);
        var kept = wished.Take(Math.Max(0, room)).ToHashSet();
        return o with
        {
            Witch = kept.Contains(WitchKey),
            Hunter = kept.Contains(HunterKey),
            Cupid = kept.Contains(CupidKey),
            LittleGirl = kept.Contains(LittleGirlKey),
            Elder = kept.Contains(ElderKey),
            Idiot = kept.Contains(IdiotKey),
            Crow = kept.Contains(CrowKey),
            Fox = kept.Contains(FoxKey),
        };
    }

    private static int Int(GameConfiguration c, string key, int fallback) =>
        c.GetOption(key) is { } raw ? int.Parse(raw, CultureInfo.InvariantCulture) : fallback;

    private static bool Bool(GameConfiguration c, string key, bool fallback) =>
        c.GetOption(key) is { } raw ? bool.Parse(raw) : fallback;
}

public sealed class WerewolfDefinition : IGameDefinition
{
    public const string Type = "werewolf";

    public string GameType => Type;
    public string DisplayName => "Loup-garou";
    public int MinPlayers => 5;
    public int MaxPlayers => 12;

    public IGameEngine Create(GameConfiguration configuration)
    {
        if (!string.Equals(configuration.GameType, Type, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException($"Configuration is for '{configuration.GameType}', not '{Type}'.");
        if (configuration.PlayerCount < MinPlayers || configuration.PlayerCount > MaxPlayers)
            throw new ArgumentException($"Werewolf needs {MinPlayers}-{MaxPlayers} players.");
        return new WerewolfEngine(configuration, WerewolfOptions.From(configuration));
    }
}
