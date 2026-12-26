using AiArena.Core.Games;
using AiArena.Core.Matches;
using AiArena.Games.Werewolf;
using static AiArena.Games.Tests.WerewolfTestKit;

namespace AiArena.Games.Tests;

public class WerewolfEngineTests
{
    private static readonly (string, string)[] NoDiscussion = [(WerewolfOptions.DiscussionSecondsKey, "0")];

    [Theory]
    [InlineData(5, 1, false)]
    [InlineData(8, 2, true)]
    [InlineData(12, 3, true)]
    public void Assigns_default_roles(int players, int wolves, bool doctor)
    {
        var engine = Create(players);

        Assert.Equal(wolves, Seats(engine, WerewolfRole.Werewolf).Length);
        Assert.Single(Seats(engine, WerewolfRole.Seer));
        Assert.Equal(doctor ? 1 : 0, Seats(engine, WerewolfRole.Doctor).Length);
    }

    [Fact]
    public void Same_seed_gives_same_roles_and_different_seeds_vary()
    {
        static string Roles(ulong seed)
        {
            var engine = Create(10, seed);
            return string.Join(',', Enumerable.Range(0, 10).Select(engine.RoleOf));
        }

        Assert.Equal(Roles(5), Roles(5));
        Assert.True(Enumerable.Range(0, 20).Select(s => Roles((ulong)s)).Distinct().Count() > 1);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(13)]
    public void Rejects_unsupported_player_counts(int players) =>
        Assert.Throws<ArgumentException>(() => Create(players));

    [Fact]
    public void Rejects_wolf_majority_configuration() =>
        Assert.Throws<ArgumentException>(() => Create(6, 1, (WerewolfOptions.WerewolvesKey, "3")));

    [Fact]
    public void Private_information_is_hidden_from_other_players()
    {
        var engine = Create(8);
        var villager = Seats(engine, WerewolfRole.Villager)[0];
        var wolf = Seats(engine, WerewolfRole.Werewolf)[0];

        var seen = engine.EventsVisibleTo(villager).ToList();
        Assert.Single(seen, e => e.Type == WerewolfEvents.RoleAssigned);
        Assert.DoesNotContain(seen, e => e.Type == WerewolfEvents.WolvesRevealed);
        Assert.Contains(engine.EventsVisibleTo(wolf), e => e.Type == WerewolfEvents.WolvesRevealed);

        // Wolves talk during their whole night chat.
        DriveActions(engine, r => r.Kind == WerewolfDecisions.WolfChat ? Speak(r, "On mange qui ?") : null,
            until: () => Has(engine, WerewolfEvents.DayStarted));

        Assert.Contains(engine.EventsVisibleTo(wolf), e => e.Type == WerewolfEvents.WolfMessage);
        Assert.DoesNotContain(engine.EventsVisibleTo(villager), e =>
            e.Type is WerewolfEvents.WolfMessage or WerewolfEvents.WolfVote or WerewolfEvents.SeerResult
                or WerewolfEvents.DoctorProtected or WerewolfEvents.MessageInterrupted
            || (e.Type is WerewolfEvents.DiscussionStarted or WerewolfEvents.DiscussionEnded && e.Phase == WerewolfPhases.Night));
    }

    [Fact]
    public void A_night_is_told_seer_then_doctor_then_wolves()
    {
        var engine = Create(8, 1, NoDiscussion);
        DriveActions(engine, r => r.Kind == WerewolfDecisions.WolfChat ? Ready(r) : null,
            until: () => Has(engine, WerewolfEvents.DayStarted));

        var order = engine.Events.Where(e => e.Type is WerewolfEvents.SeerResult or WerewolfEvents.DoctorProtected
            or WerewolfEvents.WolfVote or WerewolfEvents.WolvesChoseVictim).Select(e => e.Type).Distinct().ToList();
        Assert.Equal([WerewolfEvents.SeerResult, WerewolfEvents.DoctorProtected, WerewolfEvents.WolfVote, WerewolfEvents.WolvesChoseVictim], order);
    }

    [Fact]
    public void Rejects_invalid_actions()
    {
        var engine = Create(5, 1, NoDiscussion);
        var wolf = Seats(engine, WerewolfRole.Werewolf)[0];
        var villager = Seats(engine, WerewolfRole.Villager)[0];

        Assert.False(engine.Validate(new GameAction(villager, WerewolfActions.Kill, wolf)).IsValid);
        Assert.False(engine.Validate(new GameAction(wolf, WerewolfActions.Vote, villager)).IsValid);
        Assert.False(engine.Validate(new GameAction(wolf, WerewolfActions.Kill, wolf)).IsValid);
        Assert.False(engine.Validate(new GameAction(wolf, WerewolfActions.Kill, 99)).IsValid);
        Assert.False(engine.Validate(new GameAction(wolf, WerewolfActions.Kill)).IsValid);
        Assert.True(engine.Validate(new GameAction(wolf, WerewolfActions.Kill, villager)).IsValid);
        Assert.Throws<InvalidGameActionException>(() => engine.Apply(new GameAction(wolf, WerewolfActions.Kill, wolf)));
    }

    [Fact]
    public void Same_player_cannot_act_twice_in_a_simultaneous_step()
    {
        var engine = Create(8, 3, NoDiscussion);
        var wolf = Seats(engine, WerewolfRole.Werewolf)[0];
        Drive(engine, _ => null, until: () => engine.PendingDecisions.Any(r => r.Kind == WerewolfDecisions.WolfKill));

        var target = engine.PendingDecisions.Single(r => r.Player == wolf).Options[0].ValidTargets[0];
        engine.Apply(new GameAction(wolf, WerewolfActions.Kill, target));

        Assert.False(engine.Validate(new GameAction(wolf, WerewolfActions.Kill, target)).IsValid);
    }

    [Fact]
    public void Empty_speech_is_rejected_and_long_speech_is_clipped()
    {
        var engine = Create(8, 3, (WerewolfOptions.MaxSpeechLengthKey, "10"));
        var requests = engine.PendingDecisions;
        Assert.All(requests, r => Assert.Equal(WerewolfDecisions.WolfChat, r.Kind));

        Assert.False(engine.Validate(new GameAction(requests[0].Player, WerewolfActions.Speak, Text: "   ")).IsValid);
        engine.Apply(Speak(requests[0], new string('x', 50)));
        engine.Apply(Listen(requests[1]));

        Assert.Equal(10, All(engine, WerewolfEvents.WolfMessage).Single().Text!.Length);
    }

    // ---- Free discussion on a simulated clock ---------------------------------------------

    [Fact]
    public void Discussion_ends_at_once_when_everyone_is_ready()
    {
        var engine = Create(6, 2);
        ToDayDiscussion(engine);
        Answer(engine, r => Ready(r));

        var end = DayDiscussionEnd(engine);
        Assert.Equal("all_ready", end.Data!["reason"]);
        Assert.Equal("0", end.Data["elapsedSeconds"]);
        Assert.All(engine.PendingDecisions, r => Assert.Equal(WerewolfDecisions.DayVote, r.Kind));
    }

    [Fact]
    public void Discussion_ends_in_silence_when_everyone_only_listens()
    {
        var engine = Create(6, 2);
        ToDayDiscussion(engine);
        Answer(engine, Listen);

        Assert.Equal("silence", DayDiscussionEnd(engine).Data!["reason"]);
    }

    [Fact]
    public void Discussion_ends_when_its_duration_is_over()
    {
        var engine = Create(6, 2, (WerewolfOptions.DiscussionSecondsKey, "30"));
        DriveActions(engine, r => r.Kind == WerewolfDecisions.DayDiscussion ? Speak(r, "Je parle sans arrêt !") : null,
            until: () => engine.PendingDecisions.Any(r => r.Kind == WerewolfDecisions.DayVote));

        var start = All(engine, WerewolfEvents.DiscussionStarted).Single(e => e.Phase == WerewolfPhases.Day);
        var end = DayDiscussionEnd(engine);
        Assert.Equal("time_up", end.Data!["reason"]);
        Assert.Equal(30_000, end.TimeMs - start.TimeMs);
        Assert.All(All(engine, WerewolfEvents.Speech), e => Assert.InRange(e.TimeMs, start.TimeMs, end.TimeMs));
    }

    [Fact]
    public void A_message_appears_after_its_typing_time()
    {
        var engine = Create(6, 2, (WerewolfOptions.TypingBaseMsKey, "1000"), (WerewolfOptions.TypingMsPerCharKey, "50"));
        var talker = ToDayDiscussion(engine)[0].Player;
        var start = All(engine, WerewolfEvents.DiscussionStarted).Single(e => e.Phase == WerewolfPhases.Day).TimeMs;

        Answer(engine, Listen, (talker, r => Speak(r, "Bonjour")));

        Assert.Equal(start + 1000 + 7 * 50, All(engine, WerewolfEvents.Speech).Single().TimeMs);
    }

    [Fact]
    public void A_short_reply_overtakes_a_long_plea()
    {
        var engine = Create(6, 2);
        var requests = ToDayDiscussion(engine);
        var (pleader, interrupter) = (requests[0].Player, requests[1].Player);

        Answer(engine, Listen,
            (pleader, r => Speak(r, new string('a', 300))),
            (interrupter, r => Speak(r, "Non !")));

        var speeches = All(engine, WerewolfEvents.Speech);
        Assert.Equal(interrupter, speeches[0].Actor);
    }

    [Fact]
    public void Listeners_wake_on_a_new_message_but_sleepers_do_not()
    {
        var engine = Create(6, 2);
        var requests = ToDayDiscussion(engine);
        var (talker, sleeper) = (requests[0].Player, requests[1].Player);

        Answer(engine, Listen, (talker, r => Speak(r)), (sleeper, r => Sleep(r, 30)));

        var asked = engine.PendingDecisions.Select(r => r.Player).ToList();
        Assert.DoesNotContain(talker, asked);
        Assert.DoesNotContain(sleeper, asked);
        Assert.Equal(requests.Count - 2, asked.Count);
    }

    [Fact]
    public void A_sleeper_wakes_after_its_wait_and_sees_the_clock()
    {
        var engine = Create(6, 2, (WerewolfOptions.DiscussionSecondsKey, "120"));
        var sleeper = ToDayDiscussion(engine)[0].Player;

        Answer(engine, Listen, (sleeper, r => Sleep(r, 10)));

        var request = Assert.Single(engine.PendingDecisions);
        Assert.Equal(sleeper, request.Player);
        Assert.Equal(new PhaseClock(10_000, 120_000), request.Clock);
        Assert.Equal(110_000, request.Clock!.RemainingMs);
    }

    [Fact]
    public void Wait_duration_must_be_in_range()
    {
        var engine = Create(6, 2, (WerewolfOptions.MaxWaitSecondsKey, "60"));
        var request = ToDayDiscussion(engine)[0];

        Assert.False(engine.Validate(Sleep(request, 0)).IsValid);
        Assert.False(engine.Validate(Sleep(request, 61)).IsValid);
        Assert.True(engine.Validate(Sleep(request, 60)).IsValid);
    }

    [Fact]
    public void Speaking_again_cancels_readiness()
    {
        var engine = Create(6, 2);
        var requests = ToDayDiscussion(engine);
        var (hesitant, accuser) = (requests[0].Player, requests[1].Player);

        // The hesitant player is ready, the accuser speaks, the others are ready too.
        Answer(engine, r => Ready(r), (accuser, r => Speak(r, "Et toi, tu caches quelque chose !")));
        // The accusation wakes the ready listeners: the hesitant one answers back.
        Answer(engine, r => Ready(r), (hesitant, r => Speak(r, "Attendez, j'ai un doute !")));

        Assert.Single(All(engine, WerewolfEvents.PlayerUnready), e => e.Actor == hesitant);
        Assert.Contains(engine.PendingDecisions, r => r.Kind == WerewolfDecisions.DayDiscussion);
    }

    [Fact]
    public void With_ready_listening_for_name_only_a_named_ready_player_is_woken()
    {
        var engine = Create(6, 2, (WerewolfOptions.ReadyListensForNameKey, "true"));
        var requests = ToDayDiscussion(engine);
        var (talker, named) = (requests[0].Player, requests[1].Player);

        Answer(engine, r => Ready(r), (talker, r => Speak(r, $"{WerewolfPrompter.SeatName(named)}, tu es bien silencieux.")));

        var woken = Assert.Single(engine.PendingDecisions);
        Assert.Equal(named, woken.Player);
        Assert.Equal(WerewolfDecisions.DayDiscussion, woken.Kind);
    }

    [Fact]
    public void With_ready_listening_for_name_last_words_do_not_restart_the_discussion()
    {
        var engine = Create(6, 2, (WerewolfOptions.ReadyListensForNameKey, "true"));
        var requests = ToDayDiscussion(engine);
        var talker = requests[0].Player;

        // Everyone is ready with a last word, except one who still talks without naming anyone.
        Answer(engine, r => Ready(r, "Votons."), (talker, r => Speak(r, "Je n'ai rien à ajouter.")));

        Assert.DoesNotContain(engine.PendingDecisions, r => r.Kind == WerewolfDecisions.DayDiscussion);
        Assert.Equal(requests.Count, All(engine, WerewolfEvents.Speech).Count);
    }

    [Fact]
    public void Opening_speakers_open_the_discussion_and_the_others_join_later()
    {
        var engine = Create(8, 3, (WerewolfOptions.OpeningSpeakersKey, "2"));
        var requests = ToDayDiscussion(engine);

        Assert.Equal(2, requests.Count);
        Answer(engine, r => Speak(r, "Bonjour."));
        // The latecomers arrive a few seconds apart, after reading the first messages.
        List<DecisionRequest> Latecomers() => engine.PendingDecisions.Where(r => requests.All(q => q.Player != r.Player)).ToList();
        while (Latecomers().Count == 0)
            Answer(engine, Listen);
        Assert.True(Has(engine, WerewolfEvents.Speech));
        Assert.InRange(Latecomers().Count, 1, 2);
    }

    [Fact]
    public void Wake_per_message_asks_the_named_player_first_and_the_skipped_ones_before_silence()
    {
        var engine = Create(8, 3, (WerewolfOptions.WakePerMessageKey, "2"));
        var requests = ToDayDiscussion(engine);
        var (talker, named) = (requests[0].Player, requests[^1].Player);

        Answer(engine, Listen, (talker, r => Speak(r, $"{WerewolfPrompter.SeatName(named)}, qu'en penses-tu ?")));
        var woken = engine.PendingDecisions.Select(r => r.Player).ToList();
        Assert.Equal(2, woken.Count);
        Assert.Contains(named, woken);

        // Nobody answers: before the discussion ends in silence, every skipped listener is asked.
        Answer(engine, Listen);
        Assert.Equal(requests.Count - 1 - 2, engine.PendingDecisions.Count);
        Assert.DoesNotContain(engine.PendingDecisions, r => r.Player == talker || woken.Contains(r.Player));
    }

    [Fact]
    public void The_mayor_is_elected_on_day_one_and_votes_double()
    {
        var engine = Create(6, 2, (WerewolfOptions.MayorKey, "true"));
        ToDayDiscussion(engine);
        Answer(engine, r => Ready(r));

        var election = engine.PendingDecisions;
        Assert.All(election, r => Assert.Equal(WerewolfDecisions.MayorVote, r.Kind));
        var mayor = election[0].Player;
        Answer(engine, r => new GameAction(r.Player, WerewolfActions.Elect, mayor));
        Assert.Equal(mayor, Assert.Single(All(engine, WerewolfEvents.MayorElected)).Target);

        // Day vote: the mayor and one other against A, two others against B: 3 to 2, A goes.
        var voters = engine.PendingDecisions.Select(r => r.Player).Where(p => p != mayor).ToList();
        var (a, b) = (voters[0], voters[1]);
        Answer(engine, r => new GameAction(r.Player, WerewolfActions.Vote, r.Player == a ? b : a),
            (mayor, r => new GameAction(r.Player, WerewolfActions.Vote, a)),
            (voters[2], r => new GameAction(r.Player, WerewolfActions.Vote, b)),
            (voters[3], r => new GameAction(r.Player, WerewolfActions.Vote, b)),
            (voters[4], r => new GameAction(r.Player, WerewolfActions.Vote, a)));
        var eliminated = Assert.Single(All(engine, WerewolfEvents.PlayerEliminated));
        Assert.Equal(a, eliminated.Target);
        Assert.Equal("4", eliminated.Data!["votes"]);
    }

    [Fact]
    public void A_mayor_voted_out_appoints_a_successor()
    {
        var engine = Create(8, 2, (WerewolfOptions.MayorKey, "true"));
        ToDayDiscussion(engine);
        Answer(engine, r => Ready(r));
        var mayor = engine.PendingDecisions.Select(r => r.Player).First(p => engine.RoleOf(p) != WerewolfRole.Werewolf);
        Answer(engine, r => new GameAction(r.Player, WerewolfActions.Elect, mayor));
        Answer(engine, r => new GameAction(r.Player, WerewolfActions.Vote, r.Player == mayor ? engine.PendingDecisions.First(x => x.Player != mayor).Player : mayor));

        if (engine.IsOver) return;
        var succession = Assert.Single(engine.PendingDecisions);
        Assert.Equal(mayor, succession.Player);
        Assert.Equal(WerewolfDecisions.MayorSuccessor, succession.Kind);
        var heir = succession.Options[0].ValidTargets[0];
        engine.Apply(new GameAction(mayor, WerewolfActions.Appoint, heir));

        var appointed = Assert.Single(All(engine, WerewolfEvents.MayorAppointed));
        Assert.Equal(heir, appointed.Target);
        Assert.Equal(heir.ToString(), engine.GetPrivateState(heir)["mayor"]);
    }

    [Theory]
    [InlineData(6)]
    [InlineData(8)]
    [InlineData(10)]
    public void Games_with_every_pacing_option_and_the_mayor_always_finish(int players)
    {
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var engine = Create(players, seed,
                (WerewolfOptions.MayorKey, "true"), (WerewolfOptions.OpeningSpeakersKey, "3"),
                (WerewolfOptions.WakePerMessageKey, "2"), (WerewolfOptions.ReadyListensForNameKey, "true"));
            var turns = 0;
            DriveActions(engine, r =>
            {
                if (++turns > 20_000) throw new InvalidOperationException($"Seed {seed} does not end.");
                if (!IsDiscussion(r)) return null;
                // Some talk, naming a neighbour, some listen, some get ready.
                return (turns % 5) switch
                {
                    0 or 1 => Speak(r, $"{WerewolfPrompter.SeatName((r.Player + 1) % players)}, ton avis ?"),
                    2 => Listen(r),
                    _ => Ready(r),
                };
            });
            Assert.True(engine.IsOver);
        }
    }

    private static readonly (string, string)[] MayorFirst =
        [(WerewolfOptions.MayorKey, "true"), (WerewolfOptions.MayorFirstKey, "true")];

    /// <summary>Plays the first night with default moves, up to the first decisions of day 1.</summary>
    private static IReadOnlyList<DecisionRequest> ToDayOne(WerewolfEngine engine)
    {
        Drive(engine, _ => null, until: () => engine.PendingDecisions.Any(r => r.Kind is WerewolfDecisions.MayorCandidacy or WerewolfDecisions.DayDiscussion));
        return engine.PendingDecisions;
    }

    [Fact]
    public void With_classic_rules_the_mayor_is_elected_before_the_debate_among_candidates()
    {
        var engine = Create(8, 2, MayorFirst);
        var requests = ToDayOne(engine);
        Assert.All(requests, r => Assert.Equal(WerewolfDecisions.MayorCandidacy, r.Kind));
        var (a, b) = (requests[0].Player, requests[1].Player);

        Answer(engine, Listen, (a, r => new GameAction(r.Player, WerewolfActions.Run, Text: "Votez pour moi.")), (b, r => new GameAction(r.Player, WerewolfActions.Run, Text: "Non, moi.")));
        Assert.Equal(2, All(engine, WerewolfEvents.MayorCandidate).Count);

        // Campaign: only the candidates talk.
        Assert.All(engine.PendingDecisions, r => Assert.Equal(WerewolfDecisions.MayorCampaign, r.Kind));
        Assert.Equal(new[] { a, b }.Order(), engine.PendingDecisions.Select(r => r.Player).Order());
        Answer(engine, r => Ready(r));

        // Vote among the candidates only, then the real debate.
        Assert.All(engine.PendingDecisions, r => Assert.Equal(new[] { a, b }.Order(), r.Options[0].ValidTargets.Order()));
        Answer(engine, r => new GameAction(r.Player, WerewolfActions.Elect, b));
        Assert.Equal(b, Assert.Single(All(engine, WerewolfEvents.MayorElected)).Target);
        Assert.All(engine.PendingDecisions, r => Assert.Equal(WerewolfDecisions.DayDiscussion, r.Kind));

        // After the debate, straight to the elimination vote.
        Answer(engine, r => Ready(r));
        Assert.All(engine.PendingDecisions, r => Assert.Equal(WerewolfDecisions.DayVote, r.Kind));
    }

    [Fact]
    public void Without_timed_wait_a_campaign_with_nothing_more_to_say_ends_at_once()
    {
        var engine = Create(8, 2, [.. MayorFirst, (WerewolfOptions.TimedWaitKey, "false")]);
        var requests = ToDayOne(engine);
        var (a, b) = (requests[0].Player, requests[1].Player);
        Answer(engine, Listen, (a, r => new GameAction(r.Player, WerewolfActions.Run, Text: "Moi.")), (b, r => new GameAction(r.Player, WerewolfActions.Run, Text: "Moi aussi.")));
        Assert.Null(engine.PendingDecisions[0].Options.Single(o => o.Kind == WerewolfActions.Wait).Amount);

        // Both candidates have nothing to add: the vote opens well before the 45 s.
        var campaignStart = engine.Events.Last().TimeMs;
        Answer(engine, r => new GameAction(r.Player, WerewolfActions.Wait, Amount: 30));
        var ended = All(engine, WerewolfEvents.DiscussionEnded).Last();
        Assert.Equal("silence", ended.Data!["reason"]);
        Assert.True(ended.TimeMs - campaignStart < 10_000);
        Assert.All(engine.PendingDecisions, r => Assert.Equal(WerewolfDecisions.MayorVote, r.Kind));
    }

    [Fact]
    public void A_single_candidate_is_elected_unopposed_and_no_candidate_lets_everyone_be_elected()
    {
        var single = Create(8, 2, MayorFirst);
        var a = ToDayOne(single)[0].Player;
        Answer(single, Listen, (a, r => new GameAction(r.Player, WerewolfActions.Run, Text: "Moi.")));
        Assert.Equal(a, Assert.Single(All(single, WerewolfEvents.MayorElected)).Target);
        Assert.All(single.PendingDecisions, r => Assert.Equal(WerewolfDecisions.DayDiscussion, r.Kind));

        var none = Create(8, 2, MayorFirst);
        var alive = ToDayOne(none).Count;
        Answer(none, Listen);
        Assert.All(none.PendingDecisions, r => Assert.Equal(alive, r.Options[0].ValidTargets.Count));
    }

    [Fact]
    public void With_classic_rules_the_mayor_settles_a_tie()
    {
        var engine = Create(8, 2, [.. MayorFirst, (WerewolfOptions.DiscussionSecondsKey, "0")]);
        var mayor = ToDayOne(engine)[0].Player;
        Answer(engine, Listen, (mayor, r => new GameAction(r.Player, WerewolfActions.Run, Text: "Moi.")));

        // Two non-mayor players get the same weight of votes: the mayor (2) + one voter vs three voters.
        var voters = engine.PendingDecisions.Select(r => r.Player).Where(p => p != mayor).ToList();
        var (x, y) = (voters[0], voters[1]);
        Answer(engine, r => new GameAction(r.Player, WerewolfActions.Vote, r.Player == x ? y : x),
            (mayor, r => new GameAction(r.Player, WerewolfActions.Vote, x)),
            (voters[1], r => new GameAction(r.Player, WerewolfActions.Vote, x)),
            (voters[2], r => new GameAction(r.Player, WerewolfActions.Vote, y)),
            (voters[3], r => new GameAction(r.Player, WerewolfActions.Vote, y)),
            (voters[4], r => new GameAction(r.Player, WerewolfActions.Vote, y)),
            (voters[5], r => new GameAction(r.Player, WerewolfActions.Vote, x)));
        if (!Has(engine, WerewolfEvents.VoteTied)) return;

        var tieBreak = Assert.Single(engine.PendingDecisions);
        Assert.Equal((mayor, WerewolfDecisions.MayorTieBreak), (tieBreak.Player, tieBreak.Kind));
        engine.Apply(new GameAction(mayor, WerewolfActions.Decide, y));
        Assert.Equal(y, Assert.Single(All(engine, WerewolfEvents.PlayerEliminated)).Target);
    }

    [Fact]
    public void Without_the_mayor_option_nobody_is_elected()
    {
        var engine = Create(6, 2);
        ToDayDiscussion(engine);
        Answer(engine, r => Ready(r));
        Assert.All(engine.PendingDecisions, r => Assert.Equal(WerewolfDecisions.DayVote, r.Kind));
    }

    [Fact]
    public void Listeners_read_a_message_before_answering()
    {
        var engine = Create(6, 2, (WerewolfOptions.ReadingBaseMsKey, "1000"), (WerewolfOptions.ReadingMsPerCharKey, "30"));
        var requests = ToDayDiscussion(engine);
        var talker = requests[0].Player;
        var text = new string('a', 100);

        Answer(engine, Listen, (talker, r => Speak(r, text)));
        var published = All(engine, WerewolfEvents.Speech).Single().TimeMs;

        // Asked 1 s + 100 x 30 ms = 4 s after the message appeared, not at once.
        Assert.All(engine.PendingDecisions, r => Assert.NotEqual(talker, r.Player));
        Assert.Equal(published + 4_000, engine.ClockMs);
    }

    [Fact]
    public void With_involvement_the_named_player_is_always_asked_and_one_or_two_others()
    {
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var engine = Create(8, seed, (WerewolfOptions.InvolvementKey, "true"));
            var requests = ToDayDiscussion(engine);
            var talker = requests[0].Player;
            var named = requests[^1].Player;

            Answer(engine, r => new GameAction(r.Player, WerewolfActions.Wait, Involvement: 0.2),
                (talker, r => new GameAction(r.Player, WerewolfActions.Speak, Text: $"{WerewolfPrompter.SeatName(named)} ?", Involvement: 0.9)));

            var asked = engine.PendingDecisions.Select(r => r.Player).ToList();
            Assert.Contains(named, asked);
            Assert.InRange(asked.Count, 2, 3);
            Assert.DoesNotContain(talker, asked);
        }
    }

    [Fact]
    public void With_involvement_a_quiet_conversation_asks_fewer_players()
    {
        int Asked(double involvement, ulong seed)
        {
            var engine = Create(8, seed, (WerewolfOptions.InvolvementKey, "true"));
            var talker = ToDayDiscussion(engine)[0].Player;
            Answer(engine, r => new GameAction(r.Player, WerewolfActions.Wait, Involvement: involvement),
                (talker, r => new GameAction(r.Player, WerewolfActions.Speak, Text: "Bon.", Involvement: involvement)));
            return engine.PendingDecisions.Count;
        }
        var calm = Enumerable.Range(1, 40).Sum(s => Asked(0.05, (ulong)s));
        var heated = Enumerable.Range(1, 40).Sum(s => Asked(0.95, (ulong)s));
        Assert.True(calm < 50, $"calm {calm}");
        Assert.True(heated > 70, $"heated {heated}");
    }

    [Fact]
    public void With_the_strict_rule_a_named_player_takes_one_of_the_turns_and_calm_talk_asks_one()
    {
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var engine = Create(8, seed, (WerewolfOptions.InvolvementKey, "true"), (WerewolfOptions.InvolvementStrictKey, "true"));
            var requests = ToDayDiscussion(engine);
            var (talker, named) = (requests[0].Player, requests[^1].Player);
            // Average involvement 0.5 or less: only one player is asked, the named one.
            Answer(engine, r => new GameAction(r.Player, WerewolfActions.Wait, Involvement: 0.3),
                (talker, r => new GameAction(r.Player, WerewolfActions.Speak, Text: $"{WerewolfPrompter.SeatName(named)} ?", Involvement: 0.5)));
            Assert.Equal(named, Assert.Single(engine.PendingDecisions).Player);
        }
    }

    [Fact]
    public void The_involvement_guide_and_correction_reach_the_prompt()
    {
        var engine = Create(6, 2, (WerewolfOptions.InvolvementKey, "true"));
        ToDayDiscussion(engine);
        // Everyone speaks with involvement 1: each one's correction becomes (1 - 0.5) / 10 = 0.05.
        Answer(engine, r => new GameAction(r.Player, WerewolfActions.Speak, Text: "Hmm.", Involvement: 1.0));
        var request = engine.PendingDecisions.First();
        var player = request.Player;
        var context = new AiArena.Core.Agents.DecisionContext(player, engine.Configuration, request, engine.GetPrivateState(player), engine.Events);
        var profile = new AiArena.Core.Agents.Llm.AgentProfile();
        var prompter = new WerewolfPrompter();

        Assert.Contains("\n# Involvement\n", prompter.BuildSystemPrompt(context, profile));
        Assert.Contains("0.05 is taken off", prompter.BuildInstruction(context, profile));
    }

    private static readonly (string, string)[] StrictInvolvement =
        [(WerewolfOptions.InvolvementKey, "true"), (WerewolfOptions.InvolvementStrictKey, "true"), (WerewolfOptions.TimedWaitKey, "false")];

    private static GameAction Quiet(DecisionRequest r, params PlayerInterest[] interest) =>
        new(r.Player, WerewolfActions.Wait, Involvement: 0.5, Interest: interest);

    private static GameAction Talk(DecisionRequest r, string text = "Bon.") =>
        new(r.Player, WerewolfActions.Speak, Text: text, Involvement: 0.5);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_player_the_others_want_to_hear_is_asked_first(bool enabled)
    {
        var first = 0;
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var engine = Create(8, seed, [.. StrictInvolvement, (WerewolfOptions.InterestKey, enabled ? "true" : "false")]);
            var requests = ToDayDiscussion(engine);
            var (talker, wanted) = (requests[0].Player, requests[^1].Player);
            Answer(engine, r => Quiet(r, new PlayerInterest(wanted, 0.5)), (talker, r => Talk(r)));
            if (Assert.Single(engine.PendingDecisions).Player == wanted) first++;
        }
        if (enabled) Assert.Equal(20, first);
        else Assert.InRange(first, 0, 12);
    }

    [Fact]
    public void Interest_is_spent_once_the_player_has_spoken()
    {
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var engine = Create(8, seed, [.. StrictInvolvement, (WerewolfOptions.InterestKey, "true")]);
            var requests = ToDayDiscussion(engine);
            var (talker, wanted) = (requests[0].Player, requests[^1].Player);
            Answer(engine, r => Quiet(r, new PlayerInterest(wanted, 1)), (talker, r => Talk(r)));
            Answer(engine, r => Talk(r));
            // Someone else answers; the player just heard has no priority left.
            Answer(engine, r => Talk(r));
            Assert.DoesNotContain(wanted, engine.PendingDecisions.Select(r => r.Player));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Rising_silence_ends_up_outweighing_everything_else(bool rising)
    {
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var engine = Create(8, seed, [.. StrictInvolvement, (WerewolfOptions.InterestKey, "true"),
                (WerewolfOptions.RisingSilenceKey, rising ? "true" : "false"), (WerewolfOptions.TypingBaseMsKey, "30000"),
                (WerewolfOptions.TypingMsPerCharKey, "100"), (WerewolfOptions.DiscussionSecondsKey, "600")]);
            var requests = ToDayDiscussion(engine);
            var (slow, keen) = (requests[0].Player, requests[1].Player);
            // The keen player speaks after 30 s, the slow one after 90 s; the others stay silent.
            Answer(engine, r => new GameAction(r.Player, WerewolfActions.Wait, Involvement: 0),
                (slow, r => new GameAction(slow, WerewolfActions.Speak, Text: new string('x', 600), Involvement: 0)),
                (keen, r => new GameAction(keen, WerewolfActions.Speak, Text: "Bon.", Involvement: 1)));
            Answer(engine, r => new GameAction(r.Player, WerewolfActions.Wait, Involvement: 0, Interest: [new(keen, 1)]));

            // Keen and wanted, but heard a minute ago: only a silence that keeps growing goes first.
            Assert.Equal(!rising, Assert.Single(engine.PendingDecisions).Player == keen);
        }
    }

    [Fact]
    public void Declining_to_speak_lets_the_others_be_asked()
    {
        var engine = Create(8, 3, (WerewolfOptions.InvolvementKey, "true"), (WerewolfOptions.RisingSilenceKey, "true"),
            (WerewolfOptions.TimedWaitKey, "false"), (WerewolfOptions.DiscussionSecondsKey, "600"));
        var requests = ToDayDiscussion(engine);
        var (a, b, mute) = (requests[0].Player, requests[1].Player, requests[2].Player);
        GameAction Chat(DecisionRequest r) => new(r.Player, WerewolfActions.Speak, Involvement: 0,
            Text: $"{WerewolfPrompter.SeatName(r.Player == a ? b : a)} ?");
        GameAction Decline(DecisionRequest r) => new(r.Player, WerewolfActions.Wait, Involvement: 0);

        // Everyone speaks once but the mute; then only a and b chat, by name, and the others decline.
        Answer(engine, r => new GameAction(r.Player, WerewolfActions.Speak, Text: "Bon.", Involvement: 0), (mute, Decline), (a, Chat));
        var alone = new List<int>();
        for (var i = 0; i < 60 && engine.PendingDecisions.All(IsDiscussion); i++)
        {
            var others = engine.PendingDecisions.Select(r => r.Player).Where(p => p != a && p != b).ToList();
            if (others.Count == 1) alone.Add(others[0]);
            Answer(engine, Decline, (a, Chat), (b, Chat));
        }
        Assert.True(alone.Count >= 10, $"{alone.Count} rounds");
        Assert.Contains(mute, alone);
        Assert.True(alone.Distinct().Count() >= 4, string.Join(',', alone));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Two_players_naming_each_other_do_not_keep_the_others_out(bool rising)
    {
        var engine = Create(8, 3, [.. StrictInvolvement, (WerewolfOptions.RisingSilenceKey, rising ? "true" : "false"),
            (WerewolfOptions.DiscussionSecondsKey, "300")]);
        var requests = ToDayDiscussion(engine);
        var (a, b) = (requests[0].Player, requests[1].Player);
        GameAction Chat(DecisionRequest r) => new(r.Player, WerewolfActions.Speak, Involvement: 0.3,
            Text: $"{WerewolfPrompter.SeatName(r.Player == a ? b : a)} ?");

        Answer(engine, r => Quiet(r), (a, Chat));
        var others = new HashSet<int>();
        while (engine.PendingDecisions.All(r => r.Kind == WerewolfDecisions.DayDiscussion))
        {
            others.UnionWith(engine.PendingDecisions.Select(r => r.Player).Where(p => p != a && p != b));
            Answer(engine, r => new GameAction(r.Player, WerewolfActions.Wait, Involvement: 0.3), (a, Chat), (b, Chat));
        }
        Assert.Equal("time_up", DayDiscussionEnd(engine).Data!["reason"]);
        Assert.Equal(rising ? requests.Count - 2 : 0, others.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Involvement_is_spent_once_the_player_has_spoken(bool interest)
    {
        var keenAsked = 0;
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var engine = Create(8, seed, [.. StrictInvolvement, (WerewolfOptions.InterestKey, interest ? "true" : "false")]);
            var requests = ToDayDiscussion(engine);
            var (slow, keen) = (requests[0].Player, requests[^1].Player);
            Answer(engine, r => Talk(r),
                (slow, r => Talk(r, new string('x', 600))),
                (keen, r => new GameAction(r.Player, WerewolfActions.Speak, Text: "Bon.", Involvement: 1)));
            Answer(engine, Listen);
            if (engine.PendingDecisions.Any(r => r.Player == keen)) keenAsked++;
        }
        if (interest) Assert.InRange(keenAsked, 0, 12);
        else Assert.Equal(20, keenAsked);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Interest_is_explained_only_when_enabled(bool enabled)
    {
        var engine = Create(6, 2, (WerewolfOptions.InvolvementKey, "true"), (WerewolfOptions.InterestKey, enabled ? "true" : "false"));
        var request = ToDayDiscussion(engine)[0];
        var context = new AiArena.Core.Agents.DecisionContext(request.Player, engine.Configuration, request, engine.GetPrivateState(request.Player), engine.Events);
        var prompt = new WerewolfPrompter().BuildSystemPrompt(context, new AiArena.Core.Agents.Llm.AgentProfile());
        Assert.Equal(enabled, prompt.Contains("\n# Interest in others\n"));
        Assert.Equal(enabled, prompt.Contains("\"interest\": [{\"player\": seat number, \"score\": number}]}"));
    }

    [Fact]
    public void Ready_can_carry_a_last_word()
    {
        var engine = Create(6, 2);
        var requests = ToDayDiscussion(engine);
        Answer(engine, r => Ready(r, "Votons."));

        Assert.Equal(requests.Count, All(engine, WerewolfEvents.Speech).Count);
        Assert.Equal("all_ready", DayDiscussionEnd(engine).Data!["reason"]);
    }

    [Fact]
    public void Messages_still_being_typed_at_the_end_are_only_shown_to_spectators()
    {
        var engine = Create(6, 2, (WerewolfOptions.DiscussionSecondsKey, "5"));
        var talker = ToDayDiscussion(engine)[0].Player;

        Answer(engine, Listen, (talker, r => Speak(r, new string('a', 400))));

        var interrupted = Assert.Single(All(engine, WerewolfEvents.MessageInterrupted));
        Assert.Equal(EventVisibility.Omniscient, interrupted.Visibility);
        Assert.False(Has(engine, WerewolfEvents.Speech));
        Assert.Equal("time_up", DayDiscussionEnd(engine).Data!["reason"]);
    }

    [Fact]
    public void Event_time_never_goes_backwards()
    {
        var engine = Create(9, 4);
        DriveActions(engine, r => IsDiscussion(r) ? (r.Player % 3 == 0 ? Speak(r) : Sleep(r, 5)) : null);

        Assert.True(engine.Events.Zip(engine.Events.Skip(1)).All(p => p.First.TimeMs <= p.Second.TimeMs));
        Assert.True(engine.Events[^1].TimeMs > 0);
    }

    // ---- Outcomes -------------------------------------------------------------------------

    [Fact]
    public void Village_wins_when_last_wolf_is_eliminated()
    {
        var engine = Create(5, 1, NoDiscussion);
        var wolf = Seats(engine, WerewolfRole.Werewolf)[0];

        Drive(engine, r => r.Kind == WerewolfDecisions.DayVote && r.Player != wolf ? wolf : null);

        Assert.Equal(WerewolfTeams.Village, engine.Result!.Outcome);
        Assert.DoesNotContain(wolf, engine.Result.Winners);
        Assert.Equal(4, engine.Result.Winners.Count);
        Assert.Equal(WerewolfEvents.GameEnded, engine.Events[^1].Type);
    }

    [Fact]
    public void Werewolves_win_on_parity()
    {
        var engine = Create(5, 1, NoDiscussion);
        var wolf = Seats(engine, WerewolfRole.Werewolf)[0];

        // Nobody ever votes for the wolf.
        Drive(engine, r => r.Options[0].ValidTargets.First(t => t != wolf));

        Assert.Equal(WerewolfTeams.Werewolves, engine.Result!.Outcome);
        Assert.Equal([wolf], engine.Result.Winners);
    }

    [Fact]
    public void Doctor_protection_prevents_the_night_kill()
    {
        var engine = Create(6, 1, NoDiscussion);
        var doctor = Seats(engine, WerewolfRole.Doctor)[0];

        Drive(engine, r => r.Kind is WerewolfDecisions.WolfKill or WerewolfDecisions.DoctorProtect ? doctor : null,
            until: () => Has(engine, WerewolfEvents.DayStarted));

        Assert.True(Has(engine, WerewolfEvents.NoDeath));
        Assert.False(Has(engine, WerewolfEvents.PlayerKilled));
        Assert.True(engine.IsAlive(doctor));
    }

    [Fact]
    public void Tied_vote_eliminates_nobody_and_max_days_ends_in_a_draw()
    {
        var engine = Create(6, 1, (WerewolfOptions.DiscussionSecondsKey, "0"), (WerewolfOptions.MaxDaysKey, "1"));
        var doctor = Seats(engine, WerewolfRole.Doctor)[0];

        // Doctor saves the victim, then each player votes for their neighbour: six votes, six targets.
        Drive(engine, r => r.Kind switch
        {
            WerewolfDecisions.WolfKill or WerewolfDecisions.DoctorProtect => doctor,
            WerewolfDecisions.DayVote => (r.Player + 1) % 6,
            _ => null,
        });

        Assert.True(Has(engine, WerewolfEvents.VoteTied));
        Assert.False(Has(engine, WerewolfEvents.PlayerEliminated));
        Assert.Equal(WerewolfTeams.Draw, engine.Result!.Outcome);
        Assert.Empty(engine.Result.Winners);
    }

    [Fact]
    public void Dead_players_are_never_asked_to_act()
    {
        var engine = Create(9, 11);
        DriveActions(engine, r => IsDiscussion(r) ? Speak(r) : null, until: () =>
        {
            Assert.All(engine.PendingDecisions, r => Assert.True(engine.IsAlive(r.Player)));
            Assert.All(engine.PendingDecisions.SelectMany(r => r.Options).SelectMany(o => o.ValidTargets),
                t => Assert.True(engine.IsAlive(t)));
            return false;
        });
        Assert.True(engine.IsOver);
    }

    [Fact]
    public void Events_are_sequential()
    {
        var engine = Create(7, 2);
        Drive(engine, _ => null);
        Assert.Equal(Enumerable.Range(0, engine.Events.Count), engine.Events.Select(e => e.Sequence));
    }

    [Fact]
    public void Configuration_is_carried_into_the_replay_json()
    {
        var engine = Create(6, 77, NoDiscussion);
        var json = ArenaJson.Serialize(engine.Configuration);
        var back = ArenaJson.Deserialize<GameConfiguration>(json);

        Assert.Equal(77UL, back.Seed);
        Assert.Equal("0", back.GetOption(WerewolfOptions.DiscussionSecondsKey));
    }
}
