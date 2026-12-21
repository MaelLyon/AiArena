using AiArena.Core.Games;
using AiArena.Games.Werewolf;

namespace AiArena.Games.Tests;

public class WerewolfSideBetTests
{
    private static readonly WerewolfModule Module = new();

    /// <summary>A whole match with random targets, its events, and every short bet proposed along the way.</summary>
    private static (IReadOnlyList<GameEvent> Events, List<(int Aired, SideBet Bet)> Bets) Play(ulong seed, int players = 8)
    {
        var engine = WerewolfTestKit.Create(players, seed);
        var random = new Random((int)seed);
        WerewolfTestKit.Drive(engine, r => r.Options[0].ValidTargets.Count > 0 ? r.Options[0].ValidTargets[random.Next(r.Options[0].ValidTargets.Count)] : null);
        var events = engine.Events;
        var bets = new List<(int, SideBet)>();
        for (var aired = 0; aired <= events.Count; aired++)
            foreach (var bet in Module.SideBets(engine.Configuration, events, aired, "fr", new Random(aired)))
                bets.Add((aired, bet));
        return (events, bets);
    }

    [Theory]
    [InlineData(1UL)]
    [InlineData(2UL)]
    [InlineData(3UL)]
    [InlineData(4UL)]
    public void Short_bets_fit_twitch_and_name_the_answer_that_airs(ulong seed)
    {
        var (events, bets) = Play(seed, players: seed == 4 ? 12 : 8);

        Assert.NotEmpty(bets);
        foreach (var (aired, bet) in bets)
        {
            Assert.InRange(bet.Proposal.Title.Length, 1, BetProposal.MaxTitleLength);
            Assert.InRange(bet.Proposal.Outcomes.Count, BetProposal.MinOutcomes, BetProposal.MaxOutcomes);
            Assert.All(bet.Proposal.Outcomes, o => Assert.InRange(o.Label.Length, 1, BetProposal.MaxLabelLength));
            Assert.Equal(bet.Proposal.Outcomes.Count, bet.Proposal.Outcomes.Select(o => o.Id).Distinct().Count());
            // The answer is still to come on screen.
            Assert.InRange(bet.ResolvesAt, aired, events.Count - 1);
            if (bet.Winner is { } winner)
                Assert.Contains(winner, bet.Proposal.Outcomes.Select(o => o.Id));
            // A named player won: the settling event is about them.
            if (bet.Winner?.StartsWith("seat:") == true)
                Assert.Equal(int.Parse(bet.Winner[5..]), events[bet.ResolvesAt].Target);
        }
    }

    [Fact]
    public void Every_kind_of_question_comes_up()
    {
        var titles = Enumerable.Range(1, 6).SelectMany(seed => Play((ulong)seed).Bets).Select(b => b.Bet.Proposal.Title).ToList();

        foreach (var start in new[]
        {
            "Qui sera éliminé au vote", "Qui les loups vont-ils dévorer", "Pour qui va voter", "Qui la voyante",
            "Qui le docteur", "Y aura-t-il un mort cette nuit", "Qui mourra en premier",
        })
            Assert.Contains(titles, t => t.StartsWith(start, StringComparison.Ordinal));
    }

    [Fact]
    public void The_village_vote_is_asked_before_the_first_ballot_only()
    {
        var (events, bets) = Play(5);

        foreach (var (aired, bet) in bets.Where(b => b.Bet.Proposal.Title.StartsWith("Qui sera éliminé", StringComparison.Ordinal)))
        {
            var dayStart = events.Take(aired).ToList().FindLastIndex(e => e.Type == WerewolfEvents.DayStarted);
            Assert.True(dayStart >= 0);
            Assert.DoesNotContain(events.Skip(dayStart).Take(aired - dayStart), e => e.Type == WerewolfEvents.VoteCast);
        }
    }

    [Fact]
    public void Nothing_to_bet_on_before_the_game_starts_or_once_it_ended()
    {
        var engine = WerewolfTestKit.Create(8);
        WerewolfTestKit.Drive(engine, _ => null);

        Assert.Empty(Module.SideBets(engine.Configuration, engine.Events, 0, "fr", new Random(1)));
        Assert.Empty(Module.SideBets(engine.Configuration, engine.Events, engine.Events.Count, "en", new Random(1)));
    }
}

public class WerewolfHighlightTests
{
    [Fact]
    public void Deaths_and_the_end_are_the_highlights()
    {
        var module = new WerewolfModule();
        var engine = WerewolfTestKit.Create(8, 3);
        WerewolfTestKit.Drive(engine, _ => null);

        var highlights = engine.Events.Select(e => (e, h: module.Highlight(e, "fr"))).Where(p => p.h is not null).ToList();

        Assert.Contains(highlights, p => p.e.Type == WerewolfEvents.PlayerEliminated && p.h!.Title.EndsWith("éliminé·e par le village"));
        var (last, end) = highlights[^1];
        Assert.Equal(WerewolfEvents.GameEnded, last.Type);
        Assert.True(end!.Always);
        Assert.All(highlights.SkipLast(1), p => Assert.False(p.h!.Always));
        Assert.EndsWith("wins!", module.Highlight(last, "en")!.Title);
    }
}
