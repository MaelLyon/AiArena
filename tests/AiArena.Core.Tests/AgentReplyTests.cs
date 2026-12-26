using AiArena.Core.Agents;
using AiArena.Core.Agents.Llm;
using AiArena.Core.Games;

namespace AiArena.Core.Tests;

public class AgentReplyTests
{
    private static int? Resolve(string reference) => reference switch
    {
        "Alice" or "#0" or "0" => 0,
        "Bruno" or "#1" or "1" => 1,
        _ => null,
    };

    [Fact]
    public void Parses_json_wrapped_in_fences_and_prose()
    {
        var reply = AgentReply.Parse("""
            Voici ma réponse :
            ```json
            {"thought": "Bruno ment.", "action": "Vote", "target": 1}
            ```
            """, Resolve);

        Assert.Equal(new AgentReply("vote", 1, null, null, "Bruno ment."), reply);
    }

    [Theory]
    [InlineData("\"Alice\"")]
    [InlineData("\"#0\"")]
    [InlineData("0")]
    public void Accepts_names_and_seat_numbers_as_targets(string target) =>
        Assert.Equal(0, AgentReply.Parse($$"""{"action": "vote", "target": {{target}}}""", Resolve).Target);

    [Fact]
    public void Accepts_amounts_written_as_strings() =>
        Assert.Equal(15, AgentReply.Parse("""{"action": "wait", "amount": "15"}""", Resolve).Amount);

    [Theory]
    [InlineData("no json here")]
    [InlineData("""{"thought": "hmm"}""")]
    [InlineData("""{"action": "vote", "target": "Zoé"}""")]
    [InlineData("""{"action": "vote", """)]
    public void Rejects_unusable_replies(string raw) =>
        Assert.Throws<FormatException>(() => AgentReply.Parse(raw, Resolve));

    [Fact]
    public void Reads_interest_and_drops_malformed_entries()
    {
        var reply = AgentReply.Parse("""
            {"action": "wait", "interest": [{"player": "Alice", "score": "0.4"}, {"player": 1, "score": 3},
             {"player": "Zoé", "score": 0.5}, {"player": 1}, {"score": 1}, {"player": null, "score": 1}, 7]}
            """, Resolve);
        Assert.Equal([new PlayerInterest(0, 0.4), new PlayerInterest(1, 1)], reply.Interest!);
        Assert.Null(AgentReply.Parse("""{"action": "wait", "interest": "Alice"}""", Resolve).Interest);
    }

    [Fact]
    public void Schema_is_valid_json() =>
        Assert.Equal("object", System.Text.Json.JsonDocument.Parse(AgentReply.JsonSchema).RootElement.GetProperty("type").GetString());
}

public class MemoryAndUsageTests
{
    private static GameEvent Event(int sequence, int round) => new(sequence, round, "day", "speech", EventVisibility.Public, []);

    [Fact]
    public void Memory_policies_filter_history()
    {
        var events = Enumerable.Range(0, 10).Select(i => Event(i, 1 + i / 4)).ToList();

        Assert.Equal(10, MemoryPolicy.Parse("full").Apply(events).Count);
        Assert.Equal([7, 8, 9], MemoryPolicy.Parse("window:3").Apply(events).Select(e => e.Sequence));
        Assert.Equal([8, 9], MemoryPolicy.Parse("none").Apply(events).Select(e => e.Sequence));
        Assert.Throws<ArgumentException>(() => MemoryPolicy.Parse("forever"));
    }

    [Fact]
    public void Usage_adds_up_and_an_unpriced_call_makes_the_cost_unknown()
    {
        var priced = new ModelUsage(100, 10, 50, 0, 0.5m, 1);
        var unpriced = new ModelUsage(100, 10, 0, 0, 0m, 1, UnpricedCalls: 1);

        var total = ModelUsage.Sum([priced, priced, null]);
        Assert.Equal(new ModelUsage(200, 20, 100, 0, 1.0m, 2), total);

        var mixed = total.Add(unpriced);
        Assert.False(mixed.IsPriced);
        Assert.Equal(1.0m, mixed.CostUsd);
        Assert.Equal(3, mixed.Calls);
    }

    [Fact]
    public void Pricing_counts_cache_reads_and_writes_at_their_own_rate()
    {
        var pricing = new ModelPricing(InputPerMTok: 4m, OutputPerMTok: 20m, CacheReadPerMTok: 0.2m, CacheWritePerMTok: 5m);
        Assert.Equal(4m + 20m + 0.2m + 5m, pricing.Cost(1_000_000, 1_000_000, 1_000_000, 1_000_000));
        Assert.Equal(8m, new ModelPricing(4m, 20m).Cost(0, 0, 1_000_000, 1_000_000));
    }

    [Fact]
    public void Personalities_have_descriptions_or_use_custom_text()
    {
        Assert.Contains("confrontational", Personalities.Describe("Aggressive"));
        Assert.Equal("Tu parles en alexandrins.", Personalities.Describe("Tu parles en alexandrins."));
    }
}
