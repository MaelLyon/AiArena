using AiArena.Orchestration.Betting;

namespace AiArena.Orchestration.Tests;

public class TwitchConnectionTests
{
    private static TwitchConnection Connection(TestArena arena, TwitchSettings settings) =>
        new(settings, arena.Contexts, arena.Store, new HttpClient(), TimeProvider.System);

    [Fact]
    public void Connecting_needs_the_application_and_its_return_address()
    {
        using var arena = new TestArena();
        Assert.NotNull(Connection(arena, new TwitchSettings()).StartAuthorization().Error);
        Assert.NotNull(Connection(arena, new TwitchSettings { ClientId = "id", ClientSecret = "s" }).StartAuthorization().Error);

        var (url, error) = Connection(arena, new TwitchSettings { ClientId = "id", ClientSecret = "s", RedirectUri = "https://x.test/twitch/callback" })
            .StartAuthorization();
        Assert.Null(error);
        Assert.Contains("scope=channel%3Amanage%3Apredictions", url);
        Assert.Contains("redirect_uri=https%3A%2F%2Fx.test%2Ftwitch%2Fcallback", url);
    }

    [Fact]
    public async Task A_return_without_a_state_it_issued_is_refused()
    {
        using var arena = new TestArena();
        var twitch = Connection(arena, new TwitchSettings { ClientId = "id", ClientSecret = "s", RedirectUri = "https://x.test/cb" });
        Assert.NotNull(await twitch.CompleteAsync("code", "forged", CancellationToken.None));
        Assert.False(twitch.IsConnected);
    }

    [Fact]
    public async Task A_saved_grant_survives_a_restart()
    {
        using var arena = new TestArena();
        var settings = new TwitchSettings { ClientId = "id", ClientSecret = "s" };
        await Connection(arena, settings).SaveAsync("refresh-1");

        var restarted = Connection(arena, settings);
        Assert.False(restarted.IsConnected);
        await restarted.LoadAsync();
        Assert.True(restarted.IsConnected);
        Assert.Equal("refresh-1", restarted.RefreshToken);
    }
}
