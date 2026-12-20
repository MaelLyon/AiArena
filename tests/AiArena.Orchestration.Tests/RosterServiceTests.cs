using AiArena.Orchestration;
using AiArena.Providers;

namespace AiArena.Orchestration.Tests;

public class RosterServiceTests
{
    private static RosterService Service(TestArena arena) =>
        new(arena.Settings, arena.Contexts, PricingCatalog.CreateDefault(), arena.Store);

    [Fact]
    public async Task A_saved_roster_applies_at_once_and_survives_a_restart()
    {
        using var arena = new TestArena();
        var previous = Environment.GetEnvironmentVariable("MISTRAL_API_KEY");
        try
        {
            Environment.SetEnvironmentVariable("MISTRAL_API_KEY", "test");
            var roster = Service(arena);
            Assert.False(roster.View().FromDatabase);

            var error = await roster.SaveAsync(
                [new("random", 1, false), new(" mistral:mistral-small-latest ", 2.5, true)], DateTime.UtcNow);

            Assert.Null(error);
            var entry = Assert.Single(arena.Settings.Roster, r => r.Enabled);
            Assert.Equal(("mistral:mistral-small-latest", 2.5), (entry.Model, entry.Weight));

            // A new process starts from the configuration, then loads the saved roster.
            arena.Settings.Roster = [new RosterEntry { Model = "random" }];
            var restarted = Service(arena);
            await restarted.LoadAsync();
            Assert.True(restarted.View().FromDatabase);
            Assert.Equal(2, arena.Settings.Roster.Count);
            Assert.Equal("mistral:mistral-small-latest", Assert.Single(arena.Settings.Roster, r => r.Enabled).Model);
        }
        finally
        {
            Environment.SetEnvironmentVariable("MISTRAL_API_KEY", previous);
        }
    }

    [Theory]
    [InlineData("random", 0, true, "au moins un modèle")]
    [InlineData("acme:model", 1, true, "Fournisseur inconnu")]
    [InlineData("openrouter:some/model", 1, true, "clé")]
    [InlineData("random", 101, true, "entre 0 et")]
    [InlineData("gemini", 1, true, "fournisseur:modèle")]
    public async Task Invalid_rosters_are_refused_and_change_nothing(string model, double weight, bool enabled, string reason)
    {
        using var arena = new TestArena();
        var previous = Environment.GetEnvironmentVariable("OPENROUTER_API_KEY");
        Environment.SetEnvironmentVariable("OPENROUTER_API_KEY", null);
        try
        {
            var before = arena.Settings.Roster;
            var error = await Service(arena).SaveAsync([new(model, weight, enabled)], DateTime.UtcNow);
            Assert.Contains(reason, error);
            Assert.Same(before, arena.Settings.Roster);
        }
        finally
        {
            Environment.SetEnvironmentVariable("OPENROUTER_API_KEY", previous);
        }
    }

    [Fact]
    public async Task A_price_given_for_an_unknown_model_lets_it_play_and_is_kept()
    {
        using var arena = new TestArena();
        var pricing = PricingCatalog.CreateDefault();
        var previous = Environment.GetEnvironmentVariable("MISTRAL_API_KEY");
        try
        {
            Environment.SetEnvironmentVariable("MISTRAL_API_KEY", "test");
            var roster = new RosterService(arena.Settings, arena.Contexts, pricing, arena.Store);
            Assert.Contains("Prix inconnu", await roster.SaveAsync([new("mistral:magistral-medium-latest", 1, true)], DateTime.UtcNow));
            Assert.Contains("plus de 0", await roster.SaveAsync([new("mistral:magistral-medium-latest", 1, true, 0m, 0m)], DateTime.UtcNow));

            Assert.Null(await roster.SaveAsync([new("mistral:magistral-medium-latest", 1, true, 2m, 5m)], DateTime.UtcNow));
            Assert.Equal(2m, pricing.Find("magistral-medium-latest")!.InputPerMTok);

            // After a restart the price comes back with the roster.
            var fresh = PricingCatalog.CreateDefault();
            await new RosterService(arena.Settings, arena.Contexts, fresh, arena.Store).LoadAsync();
            Assert.Equal(5m, fresh.Find("magistral-medium-latest")!.OutputPerMTok);
            Assert.Equal(5m, Assert.Single(new RosterService(arena.Settings, arena.Contexts, fresh, arena.Store).View().Entries).OutputPerMTok);
        }
        finally
        {
            Environment.SetEnvironmentVariable("MISTRAL_API_KEY", previous);
        }
    }

    [Fact]
    public async Task Duplicates_and_unpriced_models_are_refused()
    {
        using var arena = new TestArena();
        var roster = Service(arena);
        Assert.Contains("deux fois", await roster.SaveAsync([new("random", 1, true), new("RANDOM", 1, true)], DateTime.UtcNow));

        var previous = Environment.GetEnvironmentVariable("GEMINI_API_KEY");
        try
        {
            Environment.SetEnvironmentVariable("GEMINI_API_KEY", "test");
            Assert.Contains("Prix inconnu", await roster.SaveAsync([new("gemini:gemini-unknown", 1, true)], DateTime.UtcNow));
        }
        finally
        {
            Environment.SetEnvironmentVariable("GEMINI_API_KEY", previous);
        }
    }
}