using AiArena.Core.Agents;
using AiArena.Core.Agents.Llm;
using AiArena.Core.Games;
using AiArena.Core.Matches;
using AiArena.Games.Werewolf;
using static AiArena.Games.Tests.WerewolfTestKit;

namespace AiArena.Games.Tests;

/// <summary>Day debate with one speaker at a time, chosen from the urges an arbiter gives.</summary>
public class WerewolfFloorTests
{
    private static readonly (string, string)[] Floor =
    [
        (WerewolfOptions.VeilleurKey, "true"), (WerewolfOptions.InvolvementKey, "true"), (WerewolfOptions.InterestKey, "true"),
        (WerewolfOptions.WolfChatSecondsKey, "0"), (WerewolfOptions.ReadingBaseMsKey, "1000"),
    ];

    /// <summary>Same idea as the network: one strong signal is enough, brakes multiply.</summary>
    private sealed class FakeArbiter(Func<int, bool>? fails = null) : IFloorArbiter
    {
        public int Calls;

        public Task<IReadOnlyList<PlayerInterest>> ScoreAsync(FloorRequest request, CancellationToken cancellationToken)
        {
            if (fails?.Invoke(Calls++) == true)
                throw new HttpRequestException("down");
            return Task.FromResult<IReadOnlyList<PlayerInterest>>(request.Candidates.Select(c =>
            {
                double rest = 1, brake = 1;
                for (var i = 0; i < request.Signals.Count; i++)
                    if (request.Signals[i].Effect == "up") rest *= 1 - c.Values[i] * request.Signals[i].Importance;
                    else brake *= 1 - c.Values[i] * request.Signals[i].Importance;
                return new PlayerInterest(c.Player, (1 - rest) * brake);
            }).ToList());
        }
    }

    private static WerewolfEngine AtFloor(int players = 8, ulong seed = 1, params (string, string)[] options)
    {
        var engine = Create(players, seed, [.. Floor, .. options]);
        Drive(engine, _ => null, until: () => engine.PendingDecisions.Any(r => r.Floor is not null));
        return engine;
    }

    private static DecisionRequest Pending(WerewolfEngine engine) => Assert.Single(engine.PendingDecisions);

    private static double Signal(DecisionRequest request, int player, string name)
    {
        var index = request.Floor!.Signals.ToList().FindIndex(s => s.Name == name);
        return request.Floor.Candidates.Single(c => c.Player == player).Values[index];
    }

    private static void Give(WerewolfEngine engine, int player, double urge = 0.9)
    {
        var request = Pending(engine);
        engine.Apply(new GameAction(request.Player, FloorActions.Urges, Urges: [new PlayerInterest(player, urge)]));
    }

    private static void Say(WerewolfEngine engine, string text, params PlayerMention[] mentions)
    {
        var request = Pending(engine);
        engine.Apply(new GameAction(request.Player, WerewolfActions.Speak, Text: text, Mentions: mentions));
    }

    private static int[] Candidates(WerewolfEngine engine) => Pending(engine).Floor!.Candidates.Select(c => c.Player).ToArray();

    [Fact]
    public void The_strongest_urge_gets_the_floor_and_may_pass()
    {
        var engine = AtFloor();
        var player = Candidates(engine)[2];
        Give(engine, player);
        var asked = Pending(engine);
        Assert.Equal((player, WerewolfDecisions.DayDiscussion), (asked.Player, asked.Kind));
        Assert.Equal([WerewolfActions.Speak, WerewolfActions.Wait], asked.Options.Select(o => o.Kind));

        engine.Apply(Listen(asked));
        Assert.DoesNotContain(player, Candidates(engine));      // Not asked again before someone speaks.
        Assert.False(Has(engine, WerewolfEvents.Speech));

        Give(engine, Candidates(engine)[0]);
        Say(engine, "Bon.");
        Assert.Contains(player, Candidates(engine));
        Assert.True(Signal(Pending(engine), player, "just_passed") > 0);
    }

    [Fact]
    public void What_is_said_reaches_the_signals_even_without_a_name()
    {
        var engine = AtFloor();
        var (speaker, accused, asked) = (Candidates(engine)[0], Candidates(engine)[1], Candidates(engine)[2]);
        Give(engine, speaker);
        Say(engine, $"Celui qui a voté en dernier ment. {WerewolfPrompter.SeatName(asked)}, ton avis ?", new PlayerMention(accused, MentionTones.Accuse),
            new PlayerMention(speaker, MentionTones.Accuse), new PlayerMention(99, MentionTones.Accuse), new PlayerMention(asked, "shout"));

        var request = Pending(engine);
        Assert.DoesNotContain(speaker, Candidates(engine));
        Assert.Equal(1, Signal(request, accused, "accused"));
        Assert.Equal(1, Signal(request, asked, "questioned"));
        Assert.Equal(0, Signal(request, Candidates(engine)[^1], "accused"));
        Assert.Equal([new PlayerMention(accused, MentionTones.Accuse), new PlayerMention(asked, MentionTones.Question)], request.Floor!.Debate!.Events[^1].Mentions);
    }

    [Fact]
    public void Silence_and_secrets_and_past_votes_reach_the_signals()
    {
        var engine = AtFloor(8, 1, (WerewolfOptions.DiscussionSecondsKey, "300"));
        var seer = Seats(engine, WerewolfRole.Seer)[0];
        if (Candidates(engine).Contains(seer))
            Assert.True(Signal(Pending(engine), seer, "secret") >= 0.5);

        var quiet = Candidates(engine)[^1];
        var before = Signal(Pending(engine), quiet, "silent_time");
        for (var i = 0; i < 8; i++)
        {
            Give(engine, Candidates(engine)[0]);
            Say(engine, new string('x', 200));
        }
        Assert.Equal(0, before);
        Assert.True(Signal(Pending(engine), quiet, "silent_time") > 0.5);

        // Next day: the votes of the first one count.
        DriveActions(engine, r => r.Floor is not null ? new GameAction(r.Player, FloorActions.Urges)
            : IsDiscussion(r) ? Listen(r) : null, until: () => engine.IsOver || engine.Events[^1].Round == 2 && engine.PendingDecisions.Any(r => r.Floor is not null));
        Assert.False(engine.IsOver);
        var votes = All(engine, WerewolfEvents.VoteCast);
        foreach (var player in Candidates(engine))
            Assert.Equal(votes.Any(v => v.Target == player), Signal(Pending(engine), player, "votes_last") > 0);
    }

    [Theory]
    [InlineData(null, 3000 + 100 * 150)]
    [InlineData("50", 3000 + 100 * 50)]
    public void Typing_has_its_own_speed_when_one_player_speaks_at_a_time(string? msPerChar, long expected)
    {
        var options = new List<(string, string)> { (WerewolfOptions.TypingBaseMsKey, "3000"), (WerewolfOptions.TypingMsPerCharKey, "150") };
        if (msPerChar is not null)
            options.Add((WerewolfOptions.VeilleurTypingMsPerCharKey, msPerChar));
        var engine = AtFloor(8, 1, [.. options]);
        Give(engine, Candidates(engine)[0]);
        var start = Pending(engine).Clock!.ElapsedMs;
        Say(engine, new string('a', 100));

        var spoken = engine.Events.Last(e => e.Type == WerewolfEvents.Speech).TimeMs;
        var opened = engine.Events.Last(e => e.Type == WerewolfEvents.DiscussionStarted).TimeMs;
        Assert.Equal(expected, spoken - opened - start);
    }

    [Fact]
    public void Whoever_asked_a_question_hears_the_answer()
    {
        var engine = AtFloor();
        var (asker, asked, other) = (Candidates(engine)[0], Candidates(engine)[1], Candidates(engine)[2]);
        Give(engine, asker);
        Say(engine, "Vision ou hasard ?", new PlayerMention(asked, MentionTones.Question));
        Give(engine, other);
        Say(engine, "Hum.");
        Assert.Equal(0, Signal(Pending(engine), asker, "answered"));

        Give(engine, asked);
        Say(engine, "Vision.");
        Assert.Equal(1, Signal(Pending(engine), asker, "answered"));
        Assert.Equal(0, Signal(Pending(engine), other, "answered"));
        Assert.Equal(0, Signal(Pending(engine), asker, "just_spoke"));
        Assert.True(Signal(Pending(engine), other, "just_spoke") > 0);

        Give(engine, other);
        Say(engine, "Bien.");
        Give(engine, asked);
        Say(engine, "Voilà.");      // Answered once: only fading since.
        Assert.InRange(Signal(Pending(engine), asker, "answered"), 0.01, 0.5);
    }

    [Theory]
    [InlineData("0", false)]
    [InlineData("10000", true)]
    public void Nobody_is_asked_when_too_little_time_is_left(string closingMs, bool closes)
    {
        // The first message ends 6 s before the end of the debate.
        var engine = AtFloor(8, 1, (WerewolfOptions.DiscussionSecondsKey, "20"), (WerewolfOptions.TypingBaseMsKey, "3000"), (WerewolfOptions.TypingMsPerCharKey, "100"),
            (WerewolfOptions.ReadingMsPerCharKey, "0"), (WerewolfOptions.VeilleurClosingMsKey, closingMs));
        Give(engine, Candidates(engine)[0]);
        Say(engine, new string('a', 100));
        Assert.Equal(!closes, engine.PendingDecisions.Any(r => r.Floor is not null));
        if (closes)
            Assert.Equal("time_up", DayDiscussionEnd(engine).Data!["reason"]);
    }

    [Fact]
    public void Nobody_eager_opens_once_then_the_debate_closes()
    {
        var engine = AtFloor();
        var turns = 0;
        while (engine.PendingDecisions.All(r => r.Floor is not null || r.Kind == WerewolfDecisions.DayDiscussion))
        {
            var request = Pending(engine);
            if (request.Floor is null) turns++;
            engine.Apply(request.Floor is null ? Speak(request, "Bon.") : new GameAction(request.Player, FloorActions.Urges));
        }
        Assert.Equal(1, turns);
        Assert.Equal("silence", DayDiscussionEnd(engine).Data!["reason"]);
    }

    [Fact]
    public async Task Whole_matches_ask_one_player_at_a_time_and_replay_without_the_arbiter()
    {
        for (ulong seed = 1; seed <= 10; seed++)
        {
            var arbiter = new FakeArbiter(_ => false);
            var definition = new WerewolfDefinition();
            var engine = Create(8, seed, Floor);
            var record = await new MatchRunner(new MatchRunnerOptions { FloorArbiter = arbiter })
                .RunAsync(engine, Enumerable.Range(0, 8).Select(i => (IAgent)new RandomAgent(seed * 100 + (ulong)i)).ToList());

            Assert.True(arbiter.Calls > 0);
            Assert.DoesNotContain(record.Actions, a => a.Action.Kind == FloorActions.Unavailable);
            Assert.True(Has(engine, WerewolfEvents.VoteCast));
            var times = record.Events.Where(e => e.Type == WerewolfEvents.Speech).Select(e => e.TimeMs).ToList();
            Assert.Equal(times.Count, times.Distinct().Count());
            var saved = ArenaJson.Deserialize<MatchRecord>(ArenaJson.Serialize(record));
            Assert.True(MatchReplayer.Verify(definition, saved));
        }
    }

    [Fact]
    public async Task An_arbiter_that_stops_mid_debate_leaves_the_match_going_and_is_tried_again_next_day()
    {
        var arbiter = new FakeArbiter(call => call == 3);
        var engine = Create(8, 2, Floor);
        var record = await new MatchRunner(new MatchRunnerOptions { FloorArbiter = arbiter })
            .RunAsync(engine, Enumerable.Range(0, 8).Select(i => (IAgent)new RandomAgent((ulong)i)).ToList());

        var lost = Assert.Single(record.Actions, a => a.Action.Kind == FloorActions.Unavailable);
        Assert.False(lost.IsFallback);
        Assert.Contains("down", Assert.Single(lost.Errors));
        var next = record.Actions[lost.Index + 1];
        Assert.True(next.Action.Kind is WerewolfActions.Speak or WerewolfActions.Wait or WerewolfActions.Ready);
        Assert.Contains(record.Actions, a => a.Index > lost.Index && a.Action.Kind == FloorActions.Urges);
        Assert.True(MatchReplayer.Verify(new WerewolfDefinition(), record));
    }

    [Fact]
    public async Task Without_an_arbiter_or_with_a_hanging_one_the_match_ends_as_before()
    {
        foreach (var arbiter in new IFloorArbiter?[] { null, new HangingArbiter() })
        {
            var engine = Create(6, 4, Floor);
            var record = await new MatchRunner(new MatchRunnerOptions { FloorArbiter = arbiter, FloorTimeout = TimeSpan.FromMilliseconds(50) })
                .RunAsync(engine, Enumerable.Range(0, 6).Select(i => (IAgent)new RandomAgent((ulong)i)).ToList());
            Assert.DoesNotContain(record.Actions, a => a.Action.Kind == FloorActions.Urges);
            Assert.Contains(record.Actions, a => a.Action.Kind == FloorActions.Unavailable);
        }
    }

    private sealed class HangingArbiter : IFloorArbiter
    {
        public async Task<IReadOnlyList<PlayerInterest>> ScoreAsync(FloorRequest request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return [];
        }
    }

    [Fact]
    public void Prompts_give_the_reason_to_the_speaker_only_and_leak_nothing()
    {
        var engine = Create(9, 3, (WerewolfOptions.VeilleurKey, "true"), (WerewolfOptions.InvolvementKey, "true"), (WerewolfOptions.InterestKey, "true"),
            (WerewolfOptions.WerewolvesKey, "2"));
        DriveActions(engine, r => r.Kind == WerewolfDecisions.WolfChat ? Ready(r, "SECRET_DE_MEUTE") : null,
            until: () => engine.PendingDecisions.Any(r => r.Floor is not null));
        Assert.True(Has(engine, WerewolfEvents.WolfMessage));

        var villagers = Candidates(engine).Where(p => engine.RoleOf(p) != WerewolfRole.Werewolf).ToArray();
        var (first, accused) = (villagers[0], villagers[1]);
        Give(engine, first);
        var request = Pending(engine);
        engine.Apply(new GameAction(first, WerewolfActions.Speak, Text: "Je doute.", Interest: [new PlayerInterest(accused, 0.77)],
            Mentions: [new PlayerMention(accused, MentionTones.Accuse)]));
        Give(engine, accused, 0.876);

        var prompter = new WerewolfPrompter();
        var profile = new AgentProfile();
        string PromptOf(int player)
        {
            var context = new DecisionContext(player, engine.Configuration, Pending(engine) with { Player = player }, engine.GetPrivateState(player),
                engine.EventsVisibleTo(player).ToList());
            return prompter.BuildSystemPrompt(context, profile) + string.Join('\n', prompter.RenderHistory(context, context.VisibleEvents)) + prompter.BuildInstruction(context, profile);
        }

        Assert.Contains("You have the floor because you are accused", PromptOf(accused));
        Assert.Contains("Still in play: 2 werewolf(s)", PromptOf(accused));
        Assert.Contains("\"mentions\": [{\"player\": seat number", PromptOf(accused));
        foreach (var player in villagers)
        {
            Assert.DoesNotContain("SECRET_DE_MEUTE", PromptOf(player));
            Assert.DoesNotContain("0.77", PromptOf(player));
            Assert.DoesNotContain("0.876", PromptOf(player));
            if (player != accused) Assert.DoesNotContain("You have the floor", PromptOf(player));
        }
        // Spectators neither: events carry no urge.
        Assert.DoesNotContain("0.876", ArenaJson.Serialize(engine.Events));
    }

    [Fact]
    public void Off_by_default()
    {
        var engine = Create(8, 1);
        DriveActions(engine, r => { Assert.Null(r.Floor); return null; });
        Assert.True(engine.IsOver);
    }
}
