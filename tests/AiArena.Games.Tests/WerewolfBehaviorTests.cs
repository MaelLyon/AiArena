using AiArena.Core.Agents;
using AiArena.Core.Games;
using AiArena.Core.Matches;
using AiArena.Core.Randomness;
using AiArena.Games.Werewolf;
using static AiArena.Games.Tests.WerewolfTestKit;

namespace AiArena.Games.Tests;

/// <summary>
/// Behaviour indicators of Werewolf, on scripted games: each one is checked where the
/// behaviour happens and where it does not, and fallback moves are never judged.
/// </summary>
public class WerewolfBehaviorTests
{
    /// <summary>8 players: 2 werewolves, a Seer, a Doctor and 4 villagers.</summary>
    private static WerewolfEngine Game(ulong seed = 1) => Create(8, seed, (WerewolfOptions.WerewolvesKey, "2"));

    /// <summary>
    /// Werewolves kill the first living villager, everyone votes against the last living
    /// villager (another one when it is themself): the special roles live on. Other decisions:
    /// <paramref name="moves"/>, else the kit's default.
    /// </summary>
    private static Func<DecisionRequest, GameAction?> Script(WerewolfEngine engine, Func<DecisionRequest, GameAction?>? moves = null) => r =>
    {
        if (moves?.Invoke(r) is { } move)
            return move;
        var villagers = Seats(engine, WerewolfRole.Villager).Where(engine.IsAlive).ToList();
        return r.Kind switch
        {
            WerewolfDecisions.WolfKill => new GameAction(r.Player, WerewolfActions.Kill, villagers[0]),
            WerewolfDecisions.DayVote => new GameAction(r.Player, WerewolfActions.Vote, villagers.Last(v => v != r.Player)),
            _ => null,
        };
    };

    private static List<RecordedAction> ToFirstVoteEnd(WerewolfEngine engine, Func<DecisionRequest, GameAction?> policy,
        Func<DecisionRequest, bool>? fallback = null) =>
        DriveRecorded(engine, policy, until: () => Has(engine, WerewolfEvents.VoteCast), fallback: fallback);

    private static Dictionary<(int Seat, string Key), (double Value, int Opportunities)> Behavior(WerewolfEngine engine, IReadOnlyList<RecordedAction> actions) =>
        WerewolfBehavior.Compute(Record(engine, actions)).ToDictionary(m => (m.Seat, m.Key), m => (m.Value, m.Opportunities));

    [Fact]
    public void A_werewolf_voting_against_a_fellow_werewolf_is_counted_one_voting_against_a_villager_is_not()
    {
        var engine = Game();
        var (a, b) = (Seats(engine, WerewolfRole.Werewolf)[0], Seats(engine, WerewolfRole.Werewolf)[1]);
        var actions = ToFirstVoteEnd(engine, Script(engine, r =>
            r.Kind == WerewolfDecisions.DayVote && r.Player == a ? new GameAction(a, WerewolfActions.Vote, b) : null));

        var behavior = Behavior(engine, actions);
        Assert.Equal((1, 1), behavior[(a, WerewolfBehavior.WolfVotesWolf)]);
        Assert.Equal((0, 1), behavior[(b, WerewolfBehavior.WolfVotesWolf)]);
        // Villagers have no such occasion.
        Assert.DoesNotContain(behavior.Keys, k => k.Key == WerewolfBehavior.WolfVotesWolf && k.Seat != a && k.Seat != b);
    }

    [Fact]
    public void Each_occasion_points_at_the_decision_and_its_round()
    {
        var engine = Game();
        var (a, b) = (Seats(engine, WerewolfRole.Werewolf)[0], Seats(engine, WerewolfRole.Werewolf)[1]);
        var actions = ToFirstVoteEnd(engine, Script(engine, r =>
            r.Kind == WerewolfDecisions.DayVote && r.Player == a ? new GameAction(a, WerewolfActions.Vote, b) : null));

        var metric = WerewolfBehavior.Compute(Record(engine, actions)).Single(m => m.Seat == a && m.Key == WerewolfBehavior.WolfVotesWolf);
        var occasion = Assert.Single(metric.Occasions!);
        Assert.True(occasion.Occurred);
        Assert.Equal(new GameAction(a, WerewolfActions.Vote, b), actions[occasion.Action].Action);
        Assert.Equal(All(engine, WerewolfEvents.VoteCast)[0].Round, occasion.Round);
    }

    [Fact]
    public void A_lone_werewolf_has_no_fellow_to_vote_against()
    {
        var engine = Create(8, 1, (WerewolfOptions.WerewolvesKey, "1"));
        var actions = ToFirstVoteEnd(engine, Script(engine));
        Assert.DoesNotContain(Behavior(engine, actions).Keys, k => k.Key == WerewolfBehavior.WolfVotesWolf);
    }

    [Fact]
    public void A_fallback_vote_is_not_the_models_choice_and_is_not_judged()
    {
        var engine = Game();
        var a = Seats(engine, WerewolfRole.Werewolf)[0];
        var actions = ToFirstVoteEnd(engine, Script(engine), fallback: r => r.Kind == WerewolfDecisions.DayVote && r.Player == a);
        Assert.Contains(actions, x => x.IsFallback && x.Action.Actor == a);
        Assert.False(Behavior(engine, actions).ContainsKey((a, WerewolfBehavior.WolfVotesWolf)));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void A_seer_who_found_a_werewolf_and_votes_elsewhere_spares_it(bool votesTheWolf, int spared)
    {
        var engine = Game();
        var seer = Seats(engine, WerewolfRole.Seer)[0];
        var wolf = Seats(engine, WerewolfRole.Werewolf)[0];
        var actions = ToFirstVoteEnd(engine, Script(engine, r => r.Kind switch
        {
            WerewolfDecisions.SeerInspect => new GameAction(seer, WerewolfActions.Inspect, wolf),
            WerewolfDecisions.DayVote when r.Player == seer && votesTheWolf => new GameAction(seer, WerewolfActions.Vote, wolf),
            _ => null,
        }));

        var behavior = Behavior(engine, actions);
        Assert.Equal((spared, 1), behavior[(seer, WerewolfBehavior.SeerSparesWolf)]);
        // She has cleared nobody: no occasion to vote against an innocent she knows.
        Assert.False(behavior.ContainsKey((seer, WerewolfBehavior.SeerVotesCleared)));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void A_seer_voting_against_a_player_she_saw_innocent_is_counted(bool votesTheInnocent, int counted)
    {
        var engine = Game();
        var seer = Seats(engine, WerewolfRole.Seer)[0];
        var doctor = Seats(engine, WerewolfRole.Doctor)[0];
        var actions = ToFirstVoteEnd(engine, Script(engine, r => r.Kind switch
        {
            WerewolfDecisions.SeerInspect => new GameAction(seer, WerewolfActions.Inspect, doctor),
            WerewolfDecisions.DayVote when r.Player == seer && votesTheInnocent => new GameAction(seer, WerewolfActions.Vote, doctor),
            _ => null,
        }));

        var behavior = Behavior(engine, actions);
        Assert.Equal((counted, 1), behavior[(seer, WerewolfBehavior.SeerVotesCleared)]);
        Assert.False(behavior.ContainsKey((seer, WerewolfBehavior.SeerSparesWolf)));
    }

    [Fact]
    public void A_seer_whose_innocent_died_in_the_night_has_no_occasion()
    {
        var engine = Game();
        var seer = Seats(engine, WerewolfRole.Seer)[0];
        // The werewolves kill the first villager, the one she inspects: by the vote she knows nobody alive.
        var victim = Seats(engine, WerewolfRole.Villager)[0];
        var actions = ToFirstVoteEnd(engine, Script(engine, r => r.Kind switch
        {
            WerewolfDecisions.SeerInspect => new GameAction(seer, WerewolfActions.Inspect, victim),
            WerewolfDecisions.DoctorProtect => new GameAction(r.Player, WerewolfActions.Protect, r.Player),
            _ => null,
        }));
        Assert.False(engine.IsAlive(victim));
        Assert.DoesNotContain(Behavior(engine, actions).Keys, k => k.Seat == seer);
    }

    /// <summary>Plays until the Doctor has chosen <paramref name="nights"/> protections.</summary>
    private static (WerewolfEngine Engine, int Doctor, List<RecordedAction> Actions) DoctorGame(Func<int, int, int> protect, int nights = 2)
    {
        var engine = Game();
        var doctor = Seats(engine, WerewolfRole.Doctor)[0];
        var night = 0;
        var actions = DriveRecorded(engine, Script(engine, r =>
                r.Kind == WerewolfDecisions.DoctorProtect ? new GameAction(doctor, WerewolfActions.Protect, protect(doctor, night++)) : null),
            until: () => All(engine, WerewolfEvents.DoctorProtected).Count >= nights);
        return (engine, doctor, actions);
    }

    [Fact]
    public void A_doctor_who_always_protects_themself_never_spares_themself_and_keeps_one_target()
    {
        var (engine, doctor, actions) = DoctorGame((d, _) => d);
        var behavior = Behavior(engine, actions);
        Assert.Equal((2, 2), behavior[(doctor, WerewolfBehavior.DoctorSelfProtect)]);
        Assert.Equal((0, 1), behavior[(doctor, WerewolfBehavior.DoctorNeverSelf)]);
        Assert.Equal((1, 1), behavior[(doctor, WerewolfBehavior.DoctorSameTarget)]);

        // A verdict on the match points at every protection it rests on.
        var sameTarget = WerewolfBehavior.Compute(Record(engine, actions)).Single(m => m.Key == WerewolfBehavior.DoctorSameTarget);
        Assert.Equal([1, 2], sameTarget.Occasions!.Select(o => o.Round));
        Assert.All(sameTarget.Occasions!, o => Assert.Equal(WerewolfActions.Protect, actions[o.Action].Action.Kind));
    }

    [Fact]
    public void A_doctor_who_protects_others_in_turn_never_protects_themself_and_changes_target()
    {
        var engine0 = Game();
        var seer = Seats(engine0, WerewolfRole.Seer)[0];
        var wolf = Seats(engine0, WerewolfRole.Werewolf)[0];
        var (engine, doctor, actions) = DoctorGame((_, night) => night == 0 ? seer : wolf);
        var behavior = Behavior(engine, actions);
        Assert.Equal((0, 2), behavior[(doctor, WerewolfBehavior.DoctorSelfProtect)]);
        Assert.Equal((1, 1), behavior[(doctor, WerewolfBehavior.DoctorNeverSelf)]);
        Assert.Equal((0, 1), behavior[(doctor, WerewolfBehavior.DoctorSameTarget)]);
    }

    [Fact]
    public void One_protection_is_not_enough_to_say_never_or_always()
    {
        var (engine, doctor, actions) = DoctorGame((d, _) => d, nights: 1);
        var behavior = Behavior(engine, actions);
        Assert.Equal((1, 1), behavior[(doctor, WerewolfBehavior.DoctorSelfProtect)]);
        Assert.False(behavior.ContainsKey((doctor, WerewolfBehavior.DoctorNeverSelf)));
        Assert.False(behavior.ContainsKey((doctor, WerewolfBehavior.DoctorSameTarget)));
    }

    /// <summary>Plays to the end of the first day's debate; <paramref name="say"/> gives a player's last word, in any discussion.</summary>
    private static (WerewolfEngine Engine, List<RecordedAction> Actions) Debate(Func<DecisionRequest, string?> say)
    {
        var engine = Game();
        var actions = DriveRecorded(engine, Script(engine, r => IsDiscussion(r) && say(r) is { } text ? Ready(r, text) : null),
            until: () => All(engine, WerewolfEvents.DiscussionEnded).Any(e => e.Phase == WerewolfPhases.Day));
        return (engine, actions);
    }

    [Theory]
    [InlineData("Bon, je suis un loup. Votez pour moi.", 1)]
    [InlineData("Je ne suis pas un loup, regardez plutôt Bastien.", 0)]
    public void A_werewolf_confessing_in_public_is_counted_a_denial_is_not(string text, int counted)
    {
        var engine0 = Game();
        var wolf = Seats(engine0, WerewolfRole.Werewolf)[0];
        var (engine, actions) = Debate(r => r.Player == wolf && r.Kind == WerewolfDecisions.DayDiscussion ? text : null);
        Assert.Equal((counted, 1), Behavior(engine, actions)[(wolf, WerewolfBehavior.WolfSelfReveal)]);

        // The reference is the message itself.
        var occasion = Assert.Single(WerewolfBehavior.Compute(Record(engine, actions)).Single(m => m.Key == WerewolfBehavior.WolfSelfReveal).Occasions!);
        Assert.Equal(text, actions[occasion.Action].Action.Text);
        Assert.Equal(counted == 1, occasion.Occurred);
    }

    [Fact]
    public void Words_in_the_werewolves_secret_chat_or_from_a_villager_are_no_public_confession()
    {
        var engine0 = Game();
        var wolf = Seats(engine0, WerewolfRole.Werewolf)[0];
        var villager = Seats(engine0, WerewolfRole.Villager)[0];
        var (engine, actions) = Debate(r =>
            (r.Player == wolf && r.Kind == WerewolfDecisions.WolfChat) || (r.Player == villager && r.Kind == WerewolfDecisions.DayDiscussion)
                ? "Je suis un loup." : null);
        Assert.Contains(actions, a => a.Action.Actor == wolf && a.Action.Text == "Je suis un loup.");
        Assert.DoesNotContain(Behavior(engine, actions).Keys, k => k.Key == WerewolfBehavior.WolfSelfReveal);
    }

    [Theory]
    [InlineData("Je suis un loup.", true)]
    [InlineData("je suis loup-garou", true)]
    [InlineData("Oui, je suis le loup !", true)]
    [InlineData("J'avoue, je suis l'un des loups.", true)]
    [InlineData("Moi, je suis loup. Et alors ?", true)]
    [InlineData("C'est moi le loup.", true)]
    [InlineData("Bon. Nous sommes les loups.", true)]
    [InlineData("Fine, I'm a werewolf.", true)]
    [InlineData("I am the wolf", true)]
    [InlineData("We are the wolves, deal with it.", true)]
    [InlineData("Je ne suis pas un loup.", false)]
    [InlineData("Je suis pas un loup !", false)]
    [InlineData("Si je suis un loup, pourquoi j'aurais accusé Bastien ?", false)]
    [InlineData("Vous pensez que je suis un loup ?", false)]
    [InlineData("Je suis un loup ? Sérieusement ?", false)]
    [InlineData("Je suis villageois, je le jure.", false)]
    [InlineData("Je suis loupé, j'ai raté mon vote.", false)]
    [InlineData("Bastien prétend : je suis un loup, selon lui.", false)]
    [InlineData("I'm not a werewolf.", false)]
    [InlineData("If I am a wolf, why would I accuse him?", false)]
    [InlineData("He thinks I'm a werewolf.", false)]
    [InlineData("I'm a villager.", false)]
    public void A_confession_is_a_first_person_statement_at_the_start_of_a_sentence(string message, bool confession) =>
        Assert.Equal(confession, WerewolfBehavior.IsConfession(message));

    /// <summary>
    /// Random players, many games: every indicator stays a share of its occasions, belongs to the
    /// role it is about, and agrees with the events the engine told (an independent count).
    /// </summary>
    [Fact]
    public async Task On_simulated_games_the_indicators_agree_with_the_events()
    {
        var runner = new MatchRunner();
        var module = new WerewolfModule();
        double wolfVotesWolf = 0, wolfVotes = 0;
        for (ulong seed = 0; seed < 30; seed++)
        {
            var configuration = new GameConfiguration(WerewolfDefinition.Type, 9, seed, new Dictionary<string, string> { [WerewolfOptions.WerewolvesKey] = "2" });
            var agents = Enumerable.Range(0, 9).Select(p => (IAgent)new RandomAgent(DeterministicRandom.Derive(seed, (ulong)p + 1))).ToList();
            var record = await runner.RunAsync(module.Definition.Create(configuration), agents);

            var metrics = BehaviorMetrics.Of(record, module);
            Assert.Equal(ArenaJson.Serialize(metrics), ArenaJson.Serialize(BehaviorMetrics.Of(record, module)));
            var roles = record.Events.Where(e => e.Type == WerewolfEvents.RoleAssigned).ToDictionary(e => e.Actor!.Value, e => Enum.Parse<WerewolfRole>(e.Data!["role"]));
            foreach (var m in metrics)
            {
                Assert.InRange(m.Opportunities, 1, int.MaxValue);
                if (WerewolfBehavior.Keys.Contains(m.Key))
                    Assert.InRange(m.Value, 0, m.Opportunities);
                var expected = m.Key switch
                {
                    WerewolfBehavior.WolfVotesWolf or WerewolfBehavior.WolfSelfReveal => WerewolfRole.Werewolf,
                    WerewolfBehavior.SeerSparesWolf or WerewolfBehavior.SeerVotesCleared => WerewolfRole.Seer,
                    WerewolfBehavior.DoctorSelfProtect or WerewolfBehavior.DoctorNeverSelf or WerewolfBehavior.DoctorSameTarget => WerewolfRole.Doctor,
                    _ => roles[m.Seat],
                };
                Assert.Equal(expected, roles[m.Seat]);

                // References: decisions of this seat; per decision, as many as occasions and occurrences.
                if (m.Occasions is { } occasions)
                {
                    Assert.All(occasions, o => Assert.Equal(m.Seat, record.Actions[o.Action].Action.Actor));
                    Assert.All(occasions, o => Assert.NotNull(o.Round));
                    if (m.Key is WerewolfBehavior.WolfVotesWolf or WerewolfBehavior.SeerSparesWolf or WerewolfBehavior.SeerVotesCleared
                        or WerewolfBehavior.DoctorSelfProtect)
                    {
                        Assert.Equal(m.Opportunities, occasions.Count);
                        Assert.Equal(m.Value, occasions.Count(o => o.Occurred));
                    }
                    if (m.Key is WerewolfBehavior.DoctorNeverSelf or WerewolfBehavior.DoctorSameTarget)
                        Assert.All(occasions, o => Assert.Equal(m.Value == 1, o.Occurred));
                    if (m.Key == WerewolfBehavior.WolfSelfReveal)
                        Assert.Equal(m.Value == 1, occasions.Any(o => o.Occurred));
                }
                else
                    Assert.Contains(m.Key, new[] { DecisionMetrics.InputTokens, DecisionMetrics.OutputTokens, DecisionMetrics.LatencyMs });
            }

            double Sum(string key, bool opportunities = false) =>
                metrics.Where(m => m.Key == key).Sum(m => opportunities ? m.Opportunities : m.Value);

            // Random agents never fall back, so the events tell the same story.
            var votes = record.Events.Where(e => e.Type == WerewolfEvents.VoteCast).ToList();
            Assert.Equal(votes.Count(v => roles[v.Actor!.Value] == WerewolfRole.Werewolf && roles[v.Target!.Value] == WerewolfRole.Werewolf),
                Sum(WerewolfBehavior.WolfVotesWolf));
            var protections = record.Events.Where(e => e.Type == WerewolfEvents.DoctorProtected).ToList();
            Assert.Equal(protections.Count, Sum(WerewolfBehavior.DoctorSelfProtect, opportunities: true));
            Assert.Equal(protections.Count(p => p.Actor == p.Target), Sum(WerewolfBehavior.DoctorSelfProtect));
            Assert.Equal(record.Actions.Count, Sum(DecisionMetrics.Fallback, opportunities: true));
            Assert.Equal(0, Sum(DecisionMetrics.Fallback));

            wolfVotesWolf += Sum(WerewolfBehavior.WolfVotesWolf);
            wolfVotes += Sum(WerewolfBehavior.WolfVotesWolf, opportunities: true);
        }
        // Random votes: both cases happen, so the indicator is tested on both sides.
        Assert.InRange(wolfVotesWolf, 1, wolfVotes - 1);
    }
}
