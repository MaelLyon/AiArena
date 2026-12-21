using AiArena.Core.Agents;
using AiArena.Core.Games;
using AiArena.Core.Matches;

namespace AiArena.Core.Tests;

public class DecisionMetricsTests
{
    private static RecordedAction Decision(int actor, int attempts = 1, bool fallback = false, int latencyMs = 0, ModelUsage? usage = null) =>
        new(0, new GameAction(actor, "vote", 1), attempts, fallback,
            Enumerable.Repeat("invalid", fallback ? attempts : attempts - 1).ToList(), TimeSpan.FromMilliseconds(latencyMs), Usage: usage);

    private static MatchRecord Match(params RecordedAction[] actions) => new(
        Guid.NewGuid(), new GameConfiguration("test", 2, 1), [], actions, [], new GameResult("x", [], "x"),
        DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch);

    [Fact]
    public void Every_decision_is_an_occasion_and_only_rejected_answers_count_as_invalid()
    {
        var metrics = DecisionMetrics.Of(Match(
            Decision(0),                                   // valid at once
            Decision(0, attempts: 2),                      // fixed on retry: invalid, no fallback
            Decision(0, attempts: 3, fallback: true),      // never valid: invalid and fallback
            Decision(1)));
        SeatMetric Get(int seat, string key) => metrics.Single(m => m.Seat == seat && m.Key == key);

        Assert.Equal(new SeatMetric(0, DecisionMetrics.InvalidReply, 2, 3), Get(0, DecisionMetrics.InvalidReply));
        Assert.Equal(new SeatMetric(0, DecisionMetrics.Fallback, 1, 3), Get(0, DecisionMetrics.Fallback));
        Assert.Equal(new SeatMetric(1, DecisionMetrics.InvalidReply, 0, 1), Get(1, DecisionMetrics.InvalidReply));
        Assert.Equal(new SeatMetric(1, DecisionMetrics.Fallback, 0, 1), Get(1, DecisionMetrics.Fallback));
    }

    [Fact]
    public void Tokens_and_latency_are_summed_over_the_decisions_retries_included()
    {
        var metrics = DecisionMetrics.Of(Match(
            Decision(0, latencyMs: 1000, usage: new ModelUsage(InputTokens: 100, OutputTokens: 20, CacheReadTokens: 50, CacheWriteTokens: 10, Calls: 1)),
            Decision(0, attempts: 2, latencyMs: 3000, usage: new ModelUsage(InputTokens: 200, OutputTokens: 40, Calls: 2)),
            Decision(0, latencyMs: 500)));                 // no usage: a decision that cost nothing
        double Mean(string key) { var m = metrics.Single(x => x.Key == key); return m.Value / m.Opportunities; }

        Assert.Equal((160 + 200) / 3.0, Mean(DecisionMetrics.InputTokens));
        Assert.Equal(60 / 3.0, Mean(DecisionMetrics.OutputTokens));
        Assert.Equal(4500 / 3.0, Mean(DecisionMetrics.LatencyMs));
    }

    [Fact]
    public void A_game_without_its_own_indicators_still_has_the_decisions_ones() =>
        Assert.Equal(DecisionMetrics.Keys.Count, BehaviorMetrics.Of(Match(Decision(0)), module: null).Count);
}
