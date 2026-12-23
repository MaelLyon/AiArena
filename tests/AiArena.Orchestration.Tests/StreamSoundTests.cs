using AiArena.Orchestration;

namespace AiArena.Orchestration.Tests;

public sealed class StreamSoundTests
{
    [Fact]
    public async Task Saved_volumes_survive_a_restart_and_wrong_ones_are_refused()
    {
        using var arena = new TestArena();
        var sound = new StreamSoundService(arena.Contexts, arena.Store);
        await sound.LoadAsync();
        Assert.Equal(StreamSoundService.Default, sound.Current);

        Assert.True(await sound.SaveAsync(new StreamSound(0, 35), DateTime.UtcNow));
        Assert.False(await sound.SaveAsync(new StreamSound(101, 35), DateTime.UtcNow));
        Assert.False(await sound.SaveAsync(new StreamSound(10, -1), DateTime.UtcNow));

        var restarted = new StreamSoundService(arena.Contexts, arena.Store);
        await restarted.LoadAsync();
        Assert.Equal(new StreamSound(0, 35), restarted.Current);
    }
}
