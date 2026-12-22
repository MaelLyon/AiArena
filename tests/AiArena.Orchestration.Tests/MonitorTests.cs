using AiArena.Core.Matches;
using AiArena.Orchestration.Monitoring;
using AiArena.Orchestration.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AiArena.Orchestration.Tests;

public class MonitorTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    private sealed record Seat(string Model, double HoursAgo, int Decisions = 20, int Invalid = 0, int Fallbacks = 0,
        int Timeouts = 0, int Provider = 0, int Unreadable = 0, double LatencyMs = 2000, double Tokens = 1000);

    private static async Task SeedAsync(TestArena arena, params Seat[] seats)
    {
        await using var db = await arena.Contexts.CreateDbContextAsync();
        var number = db.Matches.Count();
        foreach (var seat in seats)
        {
            var id = Guid.NewGuid();
            var tallies = new Dictionary<string, BehaviorTally>
            {
                [DecisionMetrics.InvalidReply] = new(seat.Invalid, seat.Decisions, []),
                [DecisionMetrics.Fallback] = new(seat.Fallbacks, seat.Decisions, []),
                [DecisionMetrics.LatencyMs] = new(seat.LatencyMs * seat.Decisions, seat.Decisions),
                [DecisionMetrics.InputTokens] = new(seat.Tokens * seat.Decisions, seat.Decisions),
                [DecisionErrors.Timeout] = new(seat.Timeouts, seat.Decisions, []),
                [DecisionErrors.Provider] = new(seat.Provider, seat.Decisions, []),
                [DecisionErrors.Unreadable] = new(seat.Unreadable, seat.Decisions, []),
            };
            var ended = Now.UtcDateTime.AddHours(-seat.HoursAgo);
            db.Matches.Add(new MatchEntity
            {
                Id = id, Number = ++number, GameType = "werewolf", Status = MatchStatus.Completed, CreatedAt = ended.AddMinutes(-30),
                StartedAt = ended.AddMinutes(-30), EndedAt = ended,
                Seats = [new SeatEntity { MatchId = id, Seat = 0, Model = seat.Model, BehaviorJson = ArenaJson.Serialize(tallies) }],
            });
        }
        await db.SaveChangesAsync();
    }

    private static ArenaMonitor Monitor(TestArena arena, FakeTimeProvider time, RecordingHandler? discord = null, MonitorSettings? settings = null) =>
        new(arena.Contexts, settings ?? new MonitorSettings { DiscordWebhookUrl = discord is null ? null : "https://discord.test/hook", SiteUrl = "https://arena.test" },
            new HttpClient(discord ?? new RecordingHandler()), time, NullLogger<ArenaMonitor>.Instance);

    /// <summary>Two weeks of a usual level: 12 seats a model, 20 decisions each.</summary>
    private static Seat[] Usual(string model, int invalid = 1, double latency = 2000, double tokens = 1000) =>
        Enumerable.Range(0, 12).Select(i => new Seat(model, 48 + i * 24, Invalid: invalid, Unreadable: invalid, LatencyMs: latency + i * 10, Tokens: tokens + i)).ToArray();

    [Fact]
    public async Task A_rise_of_rejected_answers_is_an_alert_that_names_the_main_kind_of_error()
    {
        using var arena = new TestArena();
        await SeedAsync(arena, [.. Usual("openai:a"), .. Usual("anthropic:b")]);
        // Today, model a fails a third of its decisions, mostly on time; b stays as usual.
        await SeedAsync(arena,
            new Seat("openai:a", 2, Invalid: 7, Timeouts: 6, Unreadable: 1), new Seat("openai:a", 5, Invalid: 6, Timeouts: 5, Unreadable: 1),
            new Seat("openai:a", 8, Invalid: 7, Timeouts: 6, Unreadable: 1),
            new Seat("anthropic:b", 2, Invalid: 1, Unreadable: 1), new Seat("anthropic:b", 5, Invalid: 1, Unreadable: 1),
            new Seat("anthropic:b", 8, Invalid: 1, Unreadable: 1));

        var findings = await Monitor(arena, new FakeTimeProvider(Now)).FindAsync();

        var alert = Assert.Single(findings);
        Assert.Equal((AlertRules.Errors, "openai:a"), (alert.Rule, alert.Model));
        Assert.Contains("33 % de réponses invalides contre 5,0 % d'habitude", alert.Title);
        Assert.Contains("délai dépassé 17", alert.Detail);
        Assert.Equal("#/behavior/error_timeout?model=openai%3Aa&days=1", alert.Link);
    }

    [Fact]
    public async Task A_model_whose_calls_fail_no_longer_answers_and_a_new_model_is_judged_on_its_own_level()
    {
        using var arena = new TestArena();
        // A new model, with no usual level: half its calls fail at the provider.
        await SeedAsync(arena,
            new Seat("google:c", 1, Invalid: 10, Fallbacks: 6, Provider: 10), new Seat("google:c", 3, Invalid: 10, Fallbacks: 6, Provider: 10));

        var findings = await Monitor(arena, new FakeTimeProvider(Now)).FindAsync();

        Assert.Equal([AlertRules.Silent, AlertRules.Errors, AlertRules.Fallbacks], findings.Select(f => f.Rule));
        Assert.All(findings, f => Assert.Equal(AlertSeverity.Critical, f.Severity));
        Assert.Contains("répond mal", findings[0].Title);
        Assert.DoesNotContain("d'habitude", findings[1].Title);
    }

    [Fact]
    public async Task Slower_answers_and_more_tokens_are_alerts_and_small_moves_are_not()
    {
        using var arena = new TestArena();
        await SeedAsync(arena, [.. Usual("openai:a"), .. Usual("anthropic:b")]);
        await SeedAsync(arena, Enumerable.Range(0, 10).SelectMany(i => new[]
        {
            new Seat("openai:a", 1 + i, LatencyMs: 5000 + i * 50, Tokens: 3000 + i),  // ×2.5 time, ×3 tokens
            new Seat("anthropic:b", 1 + i, LatencyMs: 2300 + i * 10, Tokens: 1100 + i), // a little more: not ×1.5
        }).ToArray());

        var findings = await Monitor(arena, new FakeTimeProvider(Now)).FindAsync();

        Assert.Equal([(AlertRules.Latency, "openai:a"), (AlertRules.Tokens, "openai:a")], findings.Select(f => (f.Rule, f.Model)));
        Assert.Contains("×2,5 (5,2 s contre 2,1 s)", findings[0].Title);
    }

    [Fact]
    public async Task Stopped_matches_are_an_alert_with_their_reasons()
    {
        using var arena = new TestArena();
        await using (var db = await arena.Contexts.CreateDbContextAsync())
        {
            foreach (var (number, status, reason) in new[] { (1, MatchStatus.Aborted, "Model openai:a stopped answering."), (2, MatchStatus.Failed, "Model openai:a stopped answering."), (3, MatchStatus.Completed, (string?)null) })
                db.Matches.Add(new MatchEntity
                {
                    Id = Guid.NewGuid(), Number = number, GameType = "werewolf", Status = status, Reason = reason,
                    CreatedAt = Now.UtcDateTime.AddHours(-3), EndedAt = Now.UtcDateTime.AddHours(-2),
                });
            await db.SaveChangesAsync();
        }

        var alert = Assert.Single(await Monitor(arena, new FakeTimeProvider(Now)).FindAsync());

        Assert.Equal(AlertRules.FailedMatches, alert.Rule);
        Assert.Contains("#1, #2", alert.Detail);
        Assert.Contains("Model openai:a stopped answering. (2)", alert.Detail);
    }

    [Fact]
    public async Task Fewer_scenarios_passed_at_the_same_code_version_means_the_model_changed()
    {
        using var arena = new TestArena();
        var scenarios = Enumerable.Range(0, 10).Select(_ => Guid.NewGuid()).ToList();
        await using (var db = await arena.Contexts.CreateDbContextAsync())
        {
            var index = 0;
            void Run(long number, string version, double daysAgo, double passA, double passB)
            {
                var run = new EvalRunEntity
                {
                    Id = Guid.NewGuid(), Number = number, Status = EvalRunStatus.Completed, Version = version,
                    StartedAt = Now.UtcDateTime.AddDays(-daysAgo).AddHours(-1), EndedAt = Now.UtcDateTime.AddDays(-daysAgo),
                };
                db.EvalRuns.Add(run);
                foreach (var (model, pass) in new[] { ("openai:a", passA), ("anthropic:b", passB) })
                    for (var trial = 0; trial < 4; trial++)
                        foreach (var (scenario, i) in scenarios.Select((s, i) => (s, i)))
                            db.EvalTrials.Add(new EvalTrialEntity
                            {
                                RunId = run.Id, Index = index++, ScenarioId = scenario, Model = model, Trial = trial,
                                Passed = i < pass * scenarios.Count, At = run.StartedAt,
                            });
            }
            Run(1, "abc1234", 14, 0.9, 0.8);
            Run(2, "def5678", 7, 0.9, 0.8);   // another version in between
            Run(3, "abc1234", 0.2, 0.5, 0.8); // a falls at the version of run 1; b does not move
            await db.SaveChangesAsync();
        }

        var alert = Assert.Single(await Monitor(arena, new FakeTimeProvider(Now)).FindAsync());

        Assert.Equal((AlertRules.ScenarioDrift, "openai:a"), (alert.Rule, alert.Model));
        Assert.Contains("50 % contre 90 %", alert.Title);
        Assert.Contains("#3 contre #1", alert.Detail);
    }

    [Fact]
    public async Task A_lasting_problem_is_one_alert_sent_once_until_it_stopped_for_a_day()
    {
        using var arena = new TestArena();
        await using (var db = await arena.Contexts.CreateDbContextAsync())
        {
            for (var i = 1; i <= 2; i++)
                db.Matches.Add(new MatchEntity
                {
                    Id = Guid.NewGuid(), Number = i, GameType = "werewolf", Status = MatchStatus.Failed, Reason = "No key.",
                    CreatedAt = Now.UtcDateTime.AddHours(-1),
                });
            await db.SaveChangesAsync();
        }
        var discord = new RecordingHandler();
        var time = new FakeTimeProvider(Now);
        var monitor = Monitor(arena, time, discord);
        Assert.Null((await monitor.ListAsync()).LastCheck); // listed before any check

        Assert.Single(await monitor.CheckAsync());
        time.Advance(TimeSpan.FromMinutes(15));
        Assert.Empty(await monitor.CheckAsync());                 // the same alert, seen again: no new message
        var post = Assert.Single(discord.Posts);
        Assert.Equal("https://discord.test/hook", post.Url);
        Assert.Contains("2 parties arrêtées ou échouées", post.Body);
        Assert.Contains("https://arena.test/#/admin", post.Body);

        var view = await monitor.ListAsync();
        var alert = Assert.Single(view.Alerts);
        Assert.Equal((2, true, 1), (alert.Seen, alert.Active, view.Unread));
        Assert.Equal(1, await monitor.AcknowledgeAsync(null));
        Assert.Equal(0, (await monitor.ListAsync()).Unread);

        // The matches leave the window: nothing found, the alert is no longer active.
        time.Advance(TimeSpan.FromHours(24));
        Assert.Empty(await monitor.CheckAsync());
        Assert.False(Assert.Single((await monitor.ListAsync()).Alerts).Active);

        // Found again more than a day after it was last seen: a new alert, a new message.
        await using (var db = await arena.Contexts.CreateDbContextAsync())
        {
            await db.Matches.ExecuteUpdateAsync(m => m.SetProperty(x => x.CreatedAt, time.GetUtcNow().UtcDateTime.AddHours(-1)));
        }
        time.Advance(TimeSpan.FromMinutes(15));
        Assert.Single(await monitor.CheckAsync());
        Assert.Equal(2, discord.Posts.Count);
        Assert.Equal(2, (await monitor.ListAsync()).Alerts.Count);
    }

    [Fact]
    public async Task Without_a_webhook_alerts_stay_in_the_administration()
    {
        using var arena = new TestArena();
        await SeedAsync(arena, new Seat("google:c", 1, Invalid: 10, Provider: 10), new Seat("google:c", 3, Invalid: 10, Provider: 10));
        var handler = new RecordingHandler();
        var monitor = new ArenaMonitor(arena.Contexts, new MonitorSettings(), new HttpClient(handler), new FakeTimeProvider(Now), NullLogger<ArenaMonitor>.Instance);

        Assert.NotEmpty(await monitor.CheckAsync());
        Assert.Empty(handler.Posts);
        Assert.False((await monitor.ListAsync()).Discord);
    }
}
