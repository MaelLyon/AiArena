using AiArena.Core.Games;
using AiArena.Core.Randomness;

namespace AiArena.Core.Tests;

public class DeterministicRandomTests
{
    [Fact]
    public void Matches_reference_splitmix64_output()
    {
        // Reference value of SplitMix64 for seed 0: guarantees replays survive runtime upgrades.
        Assert.Equal(0xE220A8397B1DCDAFUL, new DeterministicRandom(0).NextULong());
    }

    [Fact]
    public void Same_seed_gives_same_sequence()
    {
        var a = new DeterministicRandom(123);
        var b = new DeterministicRandom(123);
        Assert.Equal(Enumerable.Range(0, 50).Select(_ => a.NextInt(10)), Enumerable.Range(0, 50).Select(_ => b.NextInt(10)));
    }

    [Fact]
    public void NextInt_stays_in_range_and_covers_it()
    {
        var random = new DeterministicRandom(7);
        var values = Enumerable.Range(0, 1000).Select(_ => random.NextInt(6)).ToList();
        Assert.All(values, v => Assert.InRange(v, 0, 5));
        Assert.Equal(6, values.Distinct().Count());
    }

    [Fact]
    public void Shuffle_is_a_permutation()
    {
        var items = Enumerable.Range(0, 20).ToList();
        new DeterministicRandom(99).Shuffle(items);
        Assert.Equal(Enumerable.Range(0, 20), items.Order());
    }

    [Fact]
    public void Derive_gives_distinct_seeds_per_salt()
    {
        var seeds = Enumerable.Range(0, 100).Select(i => DeterministicRandom.Derive(42, (ulong)i)).ToList();
        Assert.Equal(100, seeds.Distinct().Count());
    }
}

public class GameEventVisibilityTests
{
    [Fact]
    public void Visibility_rules_are_applied()
    {
        var publicEvent = new GameEvent(0, 1, "day", "speech", EventVisibility.Public, []);
        var restricted = new GameEvent(1, 1, "night", "seer_result", EventVisibility.Restricted, [2]);
        var hidden = new GameEvent(2, 1, "night", "debug", EventVisibility.Omniscient, []);

        Assert.True(publicEvent.IsVisibleTo(0));
        Assert.True(restricted.IsVisibleTo(2));
        Assert.False(restricted.IsVisibleTo(0));
        Assert.False(hidden.IsVisibleTo(2));
    }
}
