using AiArena.Core.Agents;
using AiArena.Core.Games;
using AiArena.Core.Randomness;
using AiArena.Games.Werewolf;

/// <summary>
/// Free stand-in for a model, to compare debate systems: in a discussion it answers when a
/// message named it since its last one, otherwise it speaks three times out of ten and passes the
/// rest. It names someone in most messages. Everywhere else it plays like the random agent.
/// </summary>
internal sealed class FakePlayer(ulong seed, string name) : IAgent
{
    // Real models write about 140 characters: the time a message takes depends on it.
    private const string Filler = " Il faut regarder de près les votes et les silences avant de choisir, sinon on élimine encore un innocent.";

    private static readonly (string Tone, string Text)[] Lines =
    [
        (MentionTones.Accuse, "{0}, je te trouve louche depuis hier."),
        (MentionTones.Question, "{0}, tu en penses quoi ?"),
        (MentionTones.Defend, "Moi je fais confiance à {0}."),
        (MentionTones.Mention, "On n'a pas beaucoup entendu {0}."),
    ];

    private readonly DeterministicRandom _random = new(seed);
    private readonly RandomAgent _other = new(seed, name);

    public AgentDescriptor Descriptor { get; } = new(name, "Simulated", "fake-v1");

    public Task<AgentDecision> DecideAsync(DecisionContext context, CancellationToken cancellationToken)
    {
        if (context.Request.Kind != WerewolfDecisions.DayDiscussion)
            return _other.DecideAsync(context, cancellationToken);

        var me = context.Player;
        var speeches = context.VisibleEvents.Where(e => e.Type == WerewolfEvents.Speech).ToList();
        var named = speeches.Skip(speeches.FindLastIndex(e => e.Actor == me) + 1)
            .Any(e => e.Text!.Contains(WerewolfPrompter.SeatName(me), StringComparison.Ordinal));
        var speaks = named || _random.NextDouble() < 0.3;
        if (!speaks)
            return Answer(new GameAction(me, WerewolfActions.Wait, Involvement: 0.3));

        var dead = context.VisibleEvents
            .Where(e => e.Type is WerewolfEvents.PlayerKilled or WerewolfEvents.PlayerEliminated or WerewolfEvents.LoverDied or WerewolfEvents.HunterShot)
            .Select(e => e.Target).ToHashSet();
        var others = Enumerable.Range(0, context.Configuration.PlayerCount).Where(p => p != me && !dead.Contains(p)).ToList();
        var target = _random.Pick(others);
        var (tone, text) = _random.Pick(Lines);
        return Answer(new GameAction(me, WerewolfActions.Speak, Text: string.Format(text, WerewolfPrompter.SeatName(target)) + Filler, Involvement: 0.6,
            Interest: [new PlayerInterest(_random.Pick(others), 0.6)], Mentions: [new PlayerMention(target, tone)]));
    }

    private static Task<AgentDecision> Answer(GameAction action) => Task.FromResult(new AgentDecision(action));
}
