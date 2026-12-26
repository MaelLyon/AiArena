using AiArena.Core.Agents;
using AiArena.Core.Games;
using AiArena.Games.Werewolf;
using static AiArena.Games.Tests.WerewolfTestKit;

namespace AiArena.Games.Tests;

public class WerewolfRolesTests
{
    private static readonly (string, string) NoDoctor = (WerewolfOptions.DoctorKey, "false");
    private static readonly (string, string) NoWolfChat = (WerewolfOptions.WolfChatSecondsKey, "0");

    private static GameAction Act(DecisionRequest r, string kind, int? target = null) => new(r.Player, kind, target);

    /// <summary>Plays the first night: the pack kills <paramref name="victim"/>, the others answer by default.</summary>
    private static void FirstNight(WerewolfEngine engine, int victim, Func<DecisionRequest, GameAction?>? others = null) =>
        DriveActions(engine, r => r.Kind == WerewolfDecisions.WolfKill ? Act(r, WerewolfActions.Kill, victim) : others?.Invoke(r),
            until: () => Has(engine, WerewolfEvents.DayStarted));

    private static int Villager(WerewolfEngine engine) => Seats(engine, WerewolfRole.Villager)[0];

    [Fact]
    public void The_witch_can_save_the_victim_once()
    {
        var engine = Create(8, 1, NoDoctor, NoWolfChat, (WerewolfOptions.WitchKey, "true"));
        var witch = Seats(engine, WerewolfRole.Witch).Single();
        var victim = Villager(engine);

        FirstNight(engine, victim, r => r.Kind == WerewolfDecisions.WitchPotion ? Act(r, WerewolfActions.Heal, victim) : null);

        Assert.Equal(victim, Assert.Single(All(engine, WerewolfEvents.WitchSawVictim)).Target);
        Assert.True(Has(engine, WerewolfEvents.NoDeath));
        Assert.True(engine.IsAlive(victim));
        Assert.Equal("death", engine.GetPrivateState(witch)["potions"]);
    }

    [Fact]
    public void The_witch_can_poison_a_second_player()
    {
        var engine = Create(8, 1, NoDoctor, NoWolfChat, (WerewolfOptions.WitchKey, "true"));
        var victim = Villager(engine);
        var poisoned = Seats(engine, WerewolfRole.Werewolf)[0];

        FirstNight(engine, victim, r => r.Kind == WerewolfDecisions.WitchPotion ? Act(r, WerewolfActions.Poison, poisoned) : null);

        Assert.Equal([victim, poisoned], All(engine, WerewolfEvents.PlayerKilled).Select(e => e.Target!.Value));
        Assert.Equal("life", engine.GetPrivateState(Seats(engine, WerewolfRole.Witch).Single())["potions"]);
    }

    [Fact]
    public void A_hunter_killed_at_night_shoots_someone()
    {
        var engine = Create(8, 2, NoDoctor, NoWolfChat, (WerewolfOptions.HunterKey, "true"));
        var hunter = Seats(engine, WerewolfRole.Hunter).Single();
        var wolf = Seats(engine, WerewolfRole.Werewolf)[0];

        FirstNight(engine, hunter);
        var shot = Assert.Single(engine.PendingDecisions);
        Assert.Equal((hunter, WerewolfDecisions.HunterShot), (shot.Player, shot.Kind));
        engine.Apply(Act(shot, WerewolfActions.Shoot, wolf));

        var e = Assert.Single(All(engine, WerewolfEvents.HunterShot));
        Assert.Equal((hunter, wolf), (e.Actor!.Value, e.Target!.Value));
        Assert.False(engine.IsAlive(wolf));
        Assert.Equal(nameof(WerewolfRole.Werewolf), e.Data!["role"]);
    }

    [Fact]
    public void A_hunter_voted_out_shoots_too()
    {
        var engine = Create(8, 3, NoDoctor, NoWolfChat, (WerewolfOptions.HunterKey, "true"),
            (WerewolfOptions.DiscussionSecondsKey, "0"));
        var hunter = Seats(engine, WerewolfRole.Hunter).Single();
        FirstNight(engine, Seats(engine, WerewolfRole.Villager)[0]);

        Answer(engine, r => Act(r, WerewolfActions.Vote, r.Player == hunter ? r.Options[0].ValidTargets[0] : hunter));
        Assert.Equal(WerewolfDecisions.HunterShot, Assert.Single(engine.PendingDecisions).Kind);
    }

    [Fact]
    public void Lovers_die_together()
    {
        var engine = Create(8, 4, NoDoctor, NoWolfChat, (WerewolfOptions.CupidKey, "true"));
        var cupid = Seats(engine, WerewolfRole.Cupid).Single();
        var villagers = Seats(engine, WerewolfRole.Villager);
        var (a, b) = (villagers[0], villagers[1]);

        var first = Assert.Single(engine.PendingDecisions);
        Assert.Equal((cupid, WerewolfDecisions.CupidFirst), (first.Player, first.Kind));
        engine.Apply(Act(first, WerewolfActions.Link, a));
        var second = Assert.Single(engine.PendingDecisions);
        Assert.DoesNotContain(a, second.Options[0].ValidTargets);
        engine.Apply(Act(second, WerewolfActions.Link, b));

        var linked = Assert.Single(All(engine, WerewolfEvents.LoversLinked));
        Assert.Equal(EventVisibility.Restricted, linked.Visibility);
        Assert.Equal(new[] { cupid, a, b }.Order(), linked.Audience.Order());
        Assert.Equal($"{a},{b}", engine.GetPrivateState(b)["lovers"]);
        Assert.False(engine.GetPrivateState(villagers[2]).ContainsKey("lovers"));

        FirstNight(engine, a);
        var grief = Assert.Single(All(engine, WerewolfEvents.LoverDied));
        Assert.Equal((a, b), (grief.Actor!.Value, grief.Target!.Value));
        Assert.False(engine.IsAlive(b));
    }

    [Fact]
    public void A_werewolf_and_a_villager_in_love_win_as_the_last_two()
    {
        // 5 players, one wolf: the lovers are the wolf and a villager.
        var engine = Create(5, 5, NoDoctor, (WerewolfOptions.SeerKey, "false"), (WerewolfOptions.CupidKey, "true"),
            (WerewolfOptions.DiscussionSecondsKey, "0"));
        var wolf = Seats(engine, WerewolfRole.Werewolf).Single();
        var lover = Seats(engine, WerewolfRole.Villager)[0];
        Answer(engine, r => Act(r, WerewolfActions.Link, wolf));
        Answer(engine, r => Act(r, WerewolfActions.Link, lover));

        // The wolf kills the others one by one; the village always votes out someone else.
        DriveActions(engine, r =>
        {
            var others = r.Options[0].ValidTargets.Where(t => t != wolf && t != lover).ToList();
            return others.Count > 0 && r.Options[0].RequiresTarget ? new GameAction(r.Player, r.Options[0].Kind, others[0]) : null;
        });

        Assert.Equal(WerewolfTeams.Lovers, engine.Result!.Outcome);
        Assert.Equal(new[] { wolf, lover }.Order(), engine.Result.Winners.Order());
    }

    [Fact]
    public void The_little_girl_reads_the_wolf_chat_without_the_names()
    {
        var engine = Create(8, 6, NoDoctor, (WerewolfOptions.LittleGirlKey, "true"));
        var girl = Seats(engine, WerewolfRole.LittleGirl).Single();
        var spy = Assert.Single(engine.PendingDecisions);
        Assert.Equal((girl, WerewolfDecisions.LittleGirlSpy), (spy.Player, spy.Kind));
        engine.Apply(Act(spy, WerewolfActions.Spy));

        Answer(engine, r => Speak(r, "On mange qui ?"));
        var message = All(engine, WerewolfEvents.WolfMessage).First();
        Assert.Contains(girl, message.Audience);
        Assert.Contains(engine.Events, e => e.Type == WerewolfEvents.LittleGirlSpied && e.Audience.SequenceEqual([girl]));

        var visible = engine.Events.Where(e => e.Audience.Contains(girl)).ToList();
        var context = new DecisionContext(girl, engine.Configuration, new DecisionRequest(girl, "test", []), engine.GetPrivateState(girl), visible);
        var history = string.Join("\n", new WerewolfPrompter().RenderHistory(context, visible));
        Assert.Contains("A werewolf: «On mange qui ?»", history);
        foreach (var wolf in Seats(engine, WerewolfRole.Werewolf))
            Assert.DoesNotContain(WerewolfPrompter.SeatName(wolf), history);
    }

    [Fact]
    public void A_sleeping_little_girl_sees_nothing()
    {
        var engine = Create(8, 6, NoDoctor, (WerewolfOptions.LittleGirlKey, "true"));
        var girl = Seats(engine, WerewolfRole.LittleGirl).Single();
        engine.Apply(Listen(Assert.Single(engine.PendingDecisions)));
        Answer(engine, r => Speak(r, "On mange qui ?"));
        Assert.DoesNotContain(girl, All(engine, WerewolfEvents.WolfMessage).First().Audience);
    }

    [Fact]
    public void Optional_roles_that_do_not_fit_are_drawn_by_the_seed_keeping_a_villager()
    {
        var all = new[] { (WerewolfOptions.WitchKey, "true"), (WerewolfOptions.HunterKey, "true"), (WerewolfOptions.CupidKey, "true"), (WerewolfOptions.LittleGirlKey, "true") };
        var mixes = new HashSet<string>();
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var engine = Create(6, seed, all);
            Assert.Single(Seats(engine, WerewolfRole.Villager));
            mixes.Add(string.Join(",", Enumerable.Range(0, 6).Select(engine.RoleOf).Where(r => r >= WerewolfRole.Witch).Order()));
            // Same seed, same roles.
            Assert.Equal(Enumerable.Range(0, 6).Select(engine.RoleOf), Enumerable.Range(0, 6).Select(Create(6, seed, all).RoleOf));
        }
        Assert.True(mixes.Count > 3);
    }

    [Fact]
    public void With_the_pack_rule_a_lone_werewolf_never_comes_with_a_little_girl()
    {
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var engine = Create(6, seed, (WerewolfOptions.LittleGirlKey, "true"), (WerewolfOptions.WitchKey, "true"),
                (WerewolfOptions.LittleGirlNeedsPackKey, "true"));
            Assert.Empty(Seats(engine, WerewolfRole.LittleGirl));
        }
        Assert.Single(Seats(Create(8, 1, (WerewolfOptions.LittleGirlKey, "true"), (WerewolfOptions.LittleGirlNeedsPackKey, "true")), WerewolfRole.LittleGirl));
    }

    private static readonly (string, string) NoDebate = (WerewolfOptions.DiscussionSecondsKey, "0");

    /// <summary>The day vote: everyone votes against <paramref name="target"/>, who votes for someone else.</summary>
    private static void VoteOut(WerewolfEngine engine, int target) =>
        Answer(engine, r => Act(r, WerewolfActions.Vote, r.Player == target ? r.Options[0].ValidTargets[0] : target));

    [Fact]
    public void The_elder_survives_the_first_attack_only()
    {
        var engine = Create(8, 7, NoDoctor, NoWolfChat, NoDebate, (WerewolfOptions.ElderKey, "true"));
        var elder = Seats(engine, WerewolfRole.Elder).Single();

        FirstNight(engine, elder);
        Assert.True(engine.IsAlive(elder));
        Assert.True(Has(engine, WerewolfEvents.NoDeath));
        Assert.Equal([elder], Assert.Single(All(engine, WerewolfEvents.ElderResisted)).Audience);
        Assert.Equal("False", engine.GetPrivateState(elder)["extraLife"]);

        VoteOut(engine, Villager(engine));
        DriveActions(engine, r => r.Kind == WerewolfDecisions.WolfKill ? Act(r, WerewolfActions.Kill, elder) : null,
            until: () => All(engine, WerewolfEvents.DayStarted).Count == 2);
        Assert.False(engine.IsAlive(elder));
        Assert.False(Has(engine, WerewolfEvents.PowersLost));
    }

    [Fact]
    public void Villagers_lose_their_powers_when_the_village_kills_the_elder()
    {
        var engine = Create(8, 7, NoDoctor, NoWolfChat, NoDebate, (WerewolfOptions.ElderKey, "true"));
        var elder = Seats(engine, WerewolfRole.Elder).Single();
        FirstNight(engine, Villager(engine));

        VoteOut(engine, elder);
        Assert.False(engine.IsAlive(elder));
        Assert.Equal(elder, Assert.Single(All(engine, WerewolfEvents.PowersLost)).Actor);
        // Second night: only the werewolves are asked, not the Seer.
        Assert.All(engine.PendingDecisions, r => Assert.Equal(WerewolfDecisions.WolfKill, r.Kind));
    }

    [Fact]
    public void The_idiot_survives_the_vote_but_no_longer_votes()
    {
        var engine = Create(8, 8, NoDoctor, NoWolfChat, NoDebate, (WerewolfOptions.IdiotKey, "true"));
        var idiot = Seats(engine, WerewolfRole.Idiot).Single();
        FirstNight(engine, Villager(engine));

        VoteOut(engine, idiot);
        Assert.True(engine.IsAlive(idiot));
        Assert.Equal(idiot, Assert.Single(All(engine, WerewolfEvents.IdiotRevealed)).Target);
        Assert.False(Has(engine, WerewolfEvents.PlayerEliminated));

        Drive(engine, r => r.Options[0].ValidTargets.First(t => t != idiot),
            until: () => engine.PendingDecisions.Any(r => r.Kind == WerewolfDecisions.DayVote));
        Assert.DoesNotContain(engine.PendingDecisions, r => r.Player == idiot);
        Assert.Contains(idiot, engine.PendingDecisions[0].Options[0].ValidTargets);
    }

    [Fact]
    public void The_crow_adds_two_votes_against_their_mark()
    {
        var engine = Create(8, 9, NoDoctor, NoWolfChat, NoDebate, (WerewolfOptions.CrowKey, "true"));
        var crow = Seats(engine, WerewolfRole.Crow).Single();
        var (victim, marked) = (Seats(engine, WerewolfRole.Villager)[0], Seats(engine, WerewolfRole.Villager)[1]);

        FirstNight(engine, victim, r => r.Kind == WerewolfDecisions.CrowMark ? Act(r, WerewolfActions.Mark, marked) : null);
        Assert.Equal(marked, Assert.Single(All(engine, WerewolfEvents.CrowMarked)).Target);

        // Everyone votes against the mark, who votes for someone else: two votes more than were cast.
        VoteOut(engine, marked);
        var eliminated = Assert.Single(All(engine, WerewolfEvents.PlayerEliminated));
        var cast = All(engine, WerewolfEvents.VoteCast).Count(v => v.Target == marked);
        Assert.Equal((marked, (cast + 2).ToString()), (eliminated.Target!.Value, eliminated.Data!["votes"]));
        Assert.True(engine.IsAlive(crow));
    }

    [Fact]
    public void The_fox_keeps_their_nose_only_while_they_find_werewolves()
    {
        var engine = Create(8, 10, NoDoctor, NoWolfChat, NoDebate, (WerewolfOptions.FoxKey, "true"));
        var fox = Seats(engine, WerewolfRole.Fox).Single();
        var wolf = Seats(engine, WerewolfRole.Werewolf)[0];

        FirstNight(engine, Villager(engine), r => r.Kind == WerewolfDecisions.FoxSniff ? Act(r, WerewolfActions.Sniff, wolf) : null);
        var found = Assert.Single(All(engine, WerewolfEvents.FoxResult));
        Assert.Equal("True", found.Data!["found"]);
        Assert.Equal([fox], found.Audience);
        Assert.Contains(wolf.ToString(), found.Data["players"].Split(','));
        Assert.Equal("True", engine.GetPrivateState(fox)["nose"]);

        // Somewhere with no werewolf: the nose is lost and the fox is no longer asked.
        var alive = Enumerable.Range(0, 8).Where(engine.IsAlive).ToList();
        var clean = alive.First(p => new[] { alive[(alive.IndexOf(p) + alive.Count - 1) % alive.Count], p, alive[(alive.IndexOf(p) + 1) % alive.Count] }
            .All(q => engine.RoleOf(q) != WerewolfRole.Werewolf) && p != fox);
        VoteOut(engine, Seats(engine, WerewolfRole.Villager).First(engine.IsAlive));
        alive = Enumerable.Range(0, 8).Where(engine.IsAlive).ToList();
        clean = alive.First(p => p != fox && new[] { alive[(alive.IndexOf(p) + alive.Count - 1) % alive.Count], p, alive[(alive.IndexOf(p) + 1) % alive.Count] }
            .All(q => engine.RoleOf(q) != WerewolfRole.Werewolf));
        DriveActions(engine, r => r.Kind == WerewolfDecisions.FoxSniff ? Act(r, WerewolfActions.Sniff, clean)
                : r.Kind == WerewolfDecisions.WolfKill ? Act(r, WerewolfActions.Kill, r.Options[0].ValidTargets.First(t => t != fox)) : null,
            until: () => All(engine, WerewolfEvents.DayStarted).Count == 2);
        Assert.Equal("False", All(engine, WerewolfEvents.FoxResult)[1].Data!["found"]);
        Assert.Equal("False", engine.GetPrivateState(fox)["nose"]);
        Drive(engine, r => r.Options[0].ValidTargets.First(t => t != fox),
            until: () => engine.PendingDecisions.Any(r => r.Kind == WerewolfDecisions.WolfKill));
        Assert.DoesNotContain(engine.PendingDecisions, r => r.Kind == WerewolfDecisions.FoxSniff);
    }

    [Theory]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(10)]
    [InlineData(12)]
    public void Games_with_every_role_always_finish(int players)
    {
        for (ulong seed = 1; seed <= 30; seed++)
        {
            var engine = Create(players, seed,
                (WerewolfOptions.WitchKey, "true"), (WerewolfOptions.HunterKey, "true"), (WerewolfOptions.CupidKey, "true"),
                (WerewolfOptions.LittleGirlKey, "true"), (WerewolfOptions.MayorKey, "true"), (WerewolfOptions.OpeningSpeakersKey, "3"),
                (WerewolfOptions.ElderKey, "true"), (WerewolfOptions.IdiotKey, "true"), (WerewolfOptions.CrowKey, "true"), (WerewolfOptions.FoxKey, "true"),
                (WerewolfOptions.WakePerMessageKey, "2"), (WerewolfOptions.ReadyListensForNameKey, "true"),
                (WerewolfOptions.LittleGirlNeedsPackKey, "true"), (WerewolfOptions.ReadingBaseMsKey, seed % 2 == 0 ? "1000" : "0"), (WerewolfOptions.ReadingMsPerCharKey, "30"), (WerewolfOptions.InvolvementKey, seed % 3 == 0 ? "false" : "true"), (WerewolfOptions.InterestKey, "true"), (WerewolfOptions.RisingSilenceKey, "true"), (WerewolfOptions.VeilleurKey, seed % 4 == 0 ? "true" : "false"), (WerewolfOptions.MayorFirstKey, seed % 2 == 0 ? "true" : "false"));
            var turns = 0;
            DriveActions(engine, r =>
            {
                if (++turns > 20_000) throw new InvalidOperationException($"Seed {seed} does not end.");
                if (IsDiscussion(r))
                    return (turns % 4) switch { 0 => Speak(r, $"{WerewolfPrompter.SeatName((r.Player + 1) % players)} ?"), 1 => Listen(r), _ => Ready(r) };
                // Vary the choices: the last option and target on odd turns.
                var option = r.Options[turns % 2 == 0 ? 0 : r.Options.Count - 1];
                int? target = option.RequiresTarget ? option.ValidTargets[turns % option.ValidTargets.Count] : null;
                return new GameAction(r.Player, option.Kind, target, option.Text == TextRequirement.Required ? "Oui." : null);
            });
            Assert.True(engine.IsOver);
        }
    }
}