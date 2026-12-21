using AiArena.Games;
using AiArena.Games.Werewolf;
using AiArena.Orchestration.Betting;
using AiArena.Orchestration.Persistence;
using AiArena.Orchestration.Twitch;
using Microsoft.Extensions.Logging.Abstractions;

namespace AiArena.Orchestration.Tests;

public class ViewerWishesTests
{
    private static MatchPlan Plan(bool ranked = true) => new(
        new AiArena.Core.Games.GameConfiguration("werewolf", 6, 99, new Dictionary<string, string> { ["seer"] = "true" }),
        Enumerable.Range(0, 6).Select(_ => new SeatPlan("random", "neutral", "full", "fr")).ToList(), ranked);

    [Fact]
    public async Task A_match_takes_a_few_wishes_of_each_kind_and_keeps_the_administrators_choices()
    {
        var wishes = new ViewerWishes();
        await wishes.AddAsync(new(WishKind.Model, "openai:gpt-x", "gpt-x", "alice"));
        await wishes.AddAsync(new(WishKind.Personality, "aggressive", "agressif", "bob"));
        await wishes.AddAsync(new(WishKind.Option, WerewolfOptions.WitchKey, "Sorcière", "carl"));
        await wishes.AddAsync(new(WishKind.Option, WerewolfOptions.HunterKey, "Chasseur", "dan"));
        await wishes.AddAsync(new(WishKind.Option, WerewolfOptions.CupidKey, "Cupidon", "eve"));

        var (plan, used) = wishes.Apply(Plan(), new MatchSetup(Seats: ["anthropic:claude-y", null, null, null, null, null], Players: 6));

        Assert.Equal(["alice", "bob", "carl", "dan"], used.Select(w => w.By));
        Assert.Single(plan.Seats, s => s.Model == "openai:gpt-x");
        Assert.NotEqual("openai:gpt-x", plan.Seats[0].Model);
        Assert.Single(plan.Seats, s => s.Personality == "aggressive");
        // A personality makes it a casual match: ranked ones compare neutral players.
        Assert.False(plan.Ranked);
        Assert.Equal("true", plan.Configuration.GetOption(WerewolfOptions.WitchKey));
        Assert.Equal("true", plan.Configuration.GetOption(WerewolfOptions.HunterKey));
        Assert.Null(plan.Configuration.GetOption(WerewolfOptions.CupidKey));
        Assert.Equal("true", plan.Configuration.GetOption("seer"));
        // Applying changes nothing until the match is planned.
        Assert.Equal(5, wishes.Pending.Count);
    }

    [Fact]
    public async Task Granted_wishes_leave_the_queue_for_good_and_are_announced()
    {
        using var arena = new TestArena();
        var wishes = new ViewerWishes(arena.Contexts, arena.Store);
        GrantedWishes? heard = null;
        wishes.Granted += g => { heard = g; return Task.CompletedTask; };
        for (var i = 0; i < ViewerWishes.MaxPending; i++)
            Assert.Null(await wishes.AddAsync(new(WishKind.Model, "random", "IA", $"v{i}")));
        Assert.Equal("full", await wishes.AddAsync(new(WishKind.Model, "random", "IA", "late")));

        var (_, used) = wishes.Apply(Plan());
        await wishes.GrantAsync(used, 12);
        var restarted = new ViewerWishes(arena.Contexts, arena.Store);
        await restarted.LoadAsync();

        Assert.Equal(12, heard!.MatchNumber);
        Assert.Equal(ViewerWishes.ModelsPerMatch, heard.Wishes.Count);
        Assert.Equal(ViewerWishes.MaxPending - ViewerWishes.ModelsPerMatch, restarted.Pending.Count);
        Assert.Equal("v3", restarted.Pending[0].By);
    }

    [Fact]
    public async Task A_requested_match_is_planned_with_the_wishes_waiting()
    {
        var settings = TestArena.Defaults();
        settings.StartMode = "on-demand";
        using var arena = new TestArena(settings);
        var wishes = new ViewerWishes(arena.Contexts, arena.Store);
        await wishes.AddAsync(new(WishKind.Model, "p:wished", "wished", "alice"));
        var orchestrator = new ArenaOrchestrator(arena.Store, new LineupGenerator(settings, arena.Registry),
            new DelegateAgentFactory((_, seat, c) => new AiArena.Core.Agents.RandomAgent(c.Seed + (ulong)seat)), arena.Registry,
            new BudgetGuard(arena.Store, settings, TimeProvider.System, NullLogger<BudgetGuard>.Instance), settings, TimeProvider.System,
            NullLogger<ArenaOrchestrator>.Instance, games: GameCatalog.Modules, wishes: wishes);

        var result = await orchestrator.RequestMatchAsync();

        Assert.True(result.Accepted);
        var match = (await arena.Store.ListAsync(MatchStatus.Scheduled, 1, newestFirst: true))[0];
        Assert.Contains(match.Seats, s => s.Model == "p:wished");
        Assert.Empty(wishes.Pending);
    }

    [Fact]
    public async Task A_redemption_names_one_choice_or_is_refunded()
    {
        using var arena = new TestArena();
        var settings = TestArena.Defaults();
        settings.Roster = [new RosterEntry { Model = "anthropic:claude-x" }, new RosterEntry { Model = "openai:gpt-y@high" }, new RosterEntry { Model = "random" }];
        var twitch = new TwitchSettings { ClientId = "id", ClientSecret = "s", Rewards = true };
        var connection = new TwitchConnection(twitch, arena.Contexts, arena.Store, new HttpClient(), TimeProvider.System);
        var wishes = new ViewerWishes();
        var rewards = new TwitchRewards(new TwitchApi(new HttpClient(), twitch, connection, TimeProvider.System, NullLogger<TwitchApi>.Instance),
            twitch, settings, wishes, GameCatalog.Modules, NullLogger<TwitchRewards>.Instance);

        var (accepted, answer) = await rewards.RedeemAsync(RewardKind.Model, "GPT", "Alice", null, "r1");
        Assert.True(accepted);
        Assert.StartsWith("@Alice c'est noté : gpt-y dans une prochaine partie", answer);
        Assert.True((await rewards.RedeemAsync(RewardKind.Role, "sorciere", "Bob", null, "r2")).Accepted);
        Assert.True((await rewards.RedeemAsync(RewardKind.Personality, "Agressif", "Carl", null, "r3")).Accepted);
        var (refused, why) = await rewards.RedeemAsync(RewardKind.Model, "llama", "Dan", null, "r1");
        Assert.False(refused);
        Assert.Contains("points remboursés", why);
        Assert.Contains("claude-x, gpt-y", why);

        Assert.Equal([("openai:gpt-y@high", "gpt-y"), (WerewolfOptions.WitchKey, "Sorcière"), ("aggressive", "agressif")],
            wishes.Pending.Select(w => (w.Value, w.Label)));
        Assert.Equal(["Une IA dans la prochaine partie", "Un rôle dans la prochaine partie", "Une personnalité en jeu", "Lancer une nouvelle partie"],
            rewards.Rewards().Select(r => r.Title));
        Assert.All(rewards.Rewards(), r => Assert.InRange(r.Prompt.Length, 1, 200));
        Assert.Equal(0, rewards.Rewards().Single(r => r.Kind == RewardKind.NewMatch).Cost);
    }
}
