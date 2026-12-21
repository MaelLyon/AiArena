using AiArena.Core.Matches;
using AiArena.Games;
using AiArena.Orchestration.Persistence;
using AiArena.Orchestration.Reports;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace AiArena.Orchestration.Tests;

public class ReportStatsTests
{
    [Fact]
    public void The_wilson_interval_stays_in_bounds_and_narrows_with_data()
    {
        var (low, high) = ReportStats.Wilson(0, 10);
        Assert.Equal(0, low);
        Assert.InRange(high, 0.25, 0.35);
        var small = ReportStats.Wilson(5, 10);
        var large = ReportStats.Wilson(500, 1000);
        Assert.True(small.High - small.Low > large.High - large.Low);
        Assert.InRange(0.5, large.Low, large.High);
    }

    [Fact]
    public void A_difference_is_a_change_only_with_enough_data_and_beyond_chance()
    {
        Assert.Equal(Trend.Unknown, ReportStats.CompareRates(1, 10, 9, 10, Polarity.LowerIsBetter));
        Assert.Equal(Trend.Stable, ReportStats.CompareRates(10, 100, 12, 100, Polarity.LowerIsBetter));
        Assert.Equal(Trend.Better, ReportStats.CompareRates(30, 100, 5, 100, Polarity.LowerIsBetter));
        Assert.Equal(Trend.Worse, ReportStats.CompareRates(30, 100, 5, 100, Polarity.HigherIsBetter));
        Assert.Equal(Trend.Down, ReportStats.CompareRates(30, 100, 5, 100, Polarity.Neutral));

        double[] slow = [1000, 1100, 900, 1050, 950, 1000, 1020, 980, 1010, 990];
        double[] fast = [500, 520, 480, 510, 490, 500, 505, 495, 515, 485];
        Assert.Equal(Trend.Better, ReportStats.CompareMeans(slow, fast, Polarity.LowerIsBetter));
        Assert.Equal(Trend.Stable, ReportStats.CompareMeans(slow, slow.Reverse().ToArray(), Polarity.LowerIsBetter));
        Assert.Equal(Trend.Unknown, ReportStats.CompareMeans(slow[..3], fast, Polarity.LowerIsBetter));
    }
}

public class ReportBuilderTests
{
    private static readonly DateTime From = new(2026, 12, 14, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime To = From.AddDays(7);
    private static readonly HashSet<string> Mistakes = ["wolf_votes_wolf"];

    /// <summary>A match of two AI seats and a simulated one, with chosen invalid replies and mistakes.</summary>
    private static ReportMatch Match(DateTime ended, string version, int invalid, int mistakes, string winner = "model-a", decimal cost = 0.10m)
    {
        ReportSeat Seat(string model, int bad, int wrong) => new(model, "Villager", model == winner, cost / 2, new Dictionary<string, BehaviorTally>
        {
            [DecisionMetrics.InvalidReply] = new(bad, 10),
            [DecisionMetrics.Fallback] = new(0, 10),
            [DecisionMetrics.LatencyMs] = new(10 * 1000, 10),
            ["wolf_votes_wolf"] = new(wrong, 2),
        });
        return new ReportMatch(Guid.NewGuid(), 1, ended, version, cost, 30,
        [
            Seat("model-a", invalid, mistakes),
            Seat("model-b", invalid, mistakes),
            new ReportSeat(MatchStore.SimulatedModel, "Werewolf", winner == "random", 0, new Dictionary<string, BehaviorTally>()),
        ]);
    }

    private static ReportInput Input(IEnumerable<ReportMatch> matches, IReadOnlyList<ReportTrial>? trials = null, IReadOnlyList<ReportTrial>? previous = null) =>
        new(From, To, From.AddDays(-7), matches.ToList(), trials ?? [], previous ?? [],
            [new ReportVersion("v1", "Old prompt", null, From.AddDays(-30)), new ReportVersion("v2", "Better prompt", null, From.AddDays(1))],
            Mistakes);

    [Fact]
    public void A_version_that_cuts_invalid_replies_shows_as_better_than_the_one_before()
    {
        // The week before: v1, many invalid replies. This week: v1 for a day, then v2, few.
        var matches = Enumerable.Range(0, 12).Select(i => Match(From.AddDays(-7).AddHours(10 * i), "v1", invalid: 4, mistakes: 1))
            .Concat(Enumerable.Range(0, 2).Select(i => Match(From.AddHours(2 + i), "v1", invalid: 4, mistakes: 1)))
            .Concat(Enumerable.Range(0, 12).Select(i => Match(From.AddDays(1).AddHours(10 * i), "v2", invalid: 0, mistakes: 0)));

        var report = ReportBuilder.Build(Input(matches));

        Assert.Equal(14, report.Matches);
        Assert.Equal(12, report.PreviousMatches);
        var invalid = report.Figures.Single(f => f.Key == ReportBuilder.Invalid);
        Assert.Equal(Trend.Better, invalid.Trend);
        Assert.Equal(0.4, invalid.Previous!.Value, 3);
        // AI seats only: the simulated one has no say in the project's figures.
        Assert.Equal(28 * 10, invalid.Count);

        Assert.Equal(["v1", "v2"], report.Versions.Select(v => v.Id));
        var v2 = report.Versions[1];
        Assert.Equal("v1", v2.Previous);
        Assert.Equal("Better prompt", v2.Subject);
        Assert.Equal(Trend.Better, v2.Figures.Single(f => f.Key == ReportBuilder.Invalid).Trend);
        Assert.Equal(Trend.Better, v2.Figures.Single(f => f.Key == ReportBuilder.Mistakes).Trend);
        Assert.Null(report.Versions[0].Previous);

        Assert.Contains(report.Highlights, h => h is { Kind: "version", Version: "v2", Key: ReportBuilder.Invalid, Tone: "good" });
        Assert.Contains(report.Highlights, h => h is { Kind: "figure", Key: ReportBuilder.Invalid, Tone: "good" });
        Assert.DoesNotContain(report.Highlights, h => h.Kind == "few_data");
        Assert.Contains(report.Highlights, h => h.Kind == "no_scenarios");

        // Behaviour: the mistake indicator moved, and lower is better.
        var mistake = report.Behavior.Single(b => b.Key == "wolf_votes_wolf");
        Assert.True(mistake.Mistake);
    }

    [Fact]
    public void A_week_is_cut_in_days_a_month_in_weeks()
    {
        var week = ReportBuilder.Build(Input([Match(From.AddHours(5), "v1", 0, 0), Match(From.AddDays(3), "v1", 0, 0)]));
        Assert.Equal("day", week.SeriesStep);
        Assert.Equal(7, week.Series.Count);
        Assert.Equal([1, 0, 0, 1, 0, 0, 0], week.Series.Select(p => p.Matches));

        var month = ReportBuilder.Build(Input([]) with { To = From.AddDays(31) });
        Assert.Equal("week", month.SeriesStep);
        Assert.Equal(5, month.Series.Count);
    }

    [Fact]
    public void Models_carry_their_interval_their_scenarios_and_the_baseline_comes_last()
    {
        var matches = Enumerable.Range(0, 20).Select(i => Match(From.AddHours(i), "v1", 0, 0, winner: "model-a"));
        ReportTrial[] trials =
        [
            new(From.AddHours(1), "model-a", true, "v1"), new(From.AddHours(1), "model-a", true, "v1"),
            new(From.AddHours(1), "model-b", false, "v1"), new(From.AddHours(1), "model-c", true, "v1"),
        ];
        var report = ReportBuilder.Build(Input(matches, trials));

        Assert.Equal(["model-a", "model-b", "model-c", MatchStore.SimulatedModel], report.Models.Select(m => m.Model));
        var a = report.Models[0];
        Assert.Equal((20, 20, 1.0, 2, 1.0), (a.Games, a.Wins, a.WinRate!.Value, a.ScenarioTrials, a.ScenarioRate!.Value));
        Assert.True(a.Low > report.Models[1].High);
        Assert.Equal(0, report.Models.Single(m => m.Model == "model-c").Games);
        Assert.True(report.Models[^1].Simulated);
        Assert.Contains(report.Highlights, h => h is { Kind: "best_model", Model: "model-a", Tone: "good" });
        Assert.Equal(0.75, report.Figures.Single(f => f.Key == ReportBuilder.Scenarios).Value);
    }

    [Fact]
    public void Few_matches_are_flagged()
    {
        var report = ReportBuilder.Build(Input([Match(From.AddHours(1), "v1", 1, 0)]));
        Assert.Contains(report.Highlights, h => h is { Kind: "few_data", Count: 1 });
        Assert.All(report.Figures, f => Assert.Equal(Trend.Unknown, f.Trend));
    }
}

public class ReportServiceTests
{
    private static ReportService Service(TestArena arena, TimeProvider time) =>
        new(arena.Contexts, arena.Store, GameCatalog.Modules, time, NullLogger<ReportService>.Instance);

    [Fact]
    public async Task A_report_is_made_from_played_matches_saved_and_listed()
    {
        using var arena = new TestArena();
        var orchestrator = arena.Orchestrator();
        Assert.Equal(CycleOutcome.Completed, await orchestrator.RunCycleAsync());
        Assert.Equal(CycleOutcome.Completed, await orchestrator.RunCycleAsync());
        var reports = Service(arena, TimeProvider.System);

        var period = await reports.DefaultPeriodAsync();
        Assert.True(period.From < period.To);
        var (report, error) = await reports.GenerateAsync(ReportKinds.Manual, period.From, period.To);
        Assert.Null(error);
        Assert.Equal(2, report!.Data.Matches);
        Assert.Equal(1, report.Number);
        // Simulated matches only: no AI figure, and the report says there is little data.
        Assert.All(report.Data.Figures.Where(f => f.Key != ReportBuilder.Cost), f => Assert.Null(f.Value));
        Assert.Contains(report.Data.Highlights, h => h.Kind == "few_data");
        Assert.Equal([MatchStore.SimulatedModel], report.Data.Models.Select(m => m.Model));

        var listed = Assert.Single(await reports.ListAsync());
        Assert.Equal(2, listed.Matches);
        Assert.Equal(report.Data.Matches, (await reports.GetAsync(report.Id))!.Data.Matches);

        // The next on-demand report starts where this one ended.
        Assert.Equal(report.To, (await reports.DefaultPeriodAsync()).From);

        Assert.NotNull((await reports.GenerateAsync(ReportKinds.Manual, period.To, period.From)).Error);
        Assert.True(await reports.DeleteAsync(report.Id));
        Assert.Empty(await reports.ListAsync());
    }

    [Fact]
    public async Task Weekly_and_monthly_reports_cover_calendar_periods_once()
    {
        using var arena = new TestArena();
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero)); // Wednesday 2 December
        var reports = Service(arena, time);
        Assert.Equal(0, await reports.MakeDueAsync()); // no match yet: nothing to report on

        // A match that ended in October: the arena existed during the periods.
        Assert.Equal(CycleOutcome.Completed, await arena.Orchestrator().RunCycleAsync());
        await using (var db = await arena.Contexts.CreateDbContextAsync())
            await db.Matches.ExecuteUpdateAsync(m => m.SetProperty(x => x.EndedAt, new DateTime(2026, 10, 20, 0, 0, 0, DateTimeKind.Utc)));

        Assert.Equal(2, await reports.MakeDueAsync());
        Assert.Equal(0, await reports.MakeDueAsync());
        var list = await reports.ListAsync();
        var weekly = list.Single(r => r.Kind == ReportKinds.Weekly);
        Assert.Equal((new DateTime(2026, 11, 23), new DateTime(2026, 11, 30)), (weekly.From, weekly.To));
        Assert.Equal("Semaine du 23 novembre au 29 novembre 2026", weekly.Title);
        var monthly = list.Single(r => r.Kind == ReportKinds.Monthly);
        Assert.Equal((new DateTime(2026, 11, 1), new DateTime(2026, 12, 1)), (monthly.From, monthly.To));
        Assert.Equal("Novembre 2026", monthly.Title);

        // A week later: one more weekly report, no new monthly one.
        time.Advance(TimeSpan.FromDays(7));
        Assert.Equal(1, await reports.MakeDueAsync());

        await reports.SaveSettingsAsync(new ReportSettings(false, false));
        time.Advance(TimeSpan.FromDays(31));
        Assert.Equal(0, await reports.MakeDueAsync());
    }

    [Fact]
    public async Task Each_match_keeps_the_version_of_the_code_that_played_it()
    {
        using var arena = new TestArena();
        var version = new ArenaVersion("abc1234", "Better prompt", new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc));
        var store = new MatchStore(arena.Contexts) { Version = version.Id };
        await version.RegisterAsync(arena.Contexts, store, DateTime.UtcNow);
        await version.RegisterAsync(arena.Contexts, store, DateTime.UtcNow);

        var match = await store.ScheduleAsync(new LineupGenerator(arena.Settings, arena.Registry).Create(7, 1), DateTime.UtcNow);
        await store.MarkRunningAsync(match.Id, Enumerable.Range(0, match.Seats.Count).Select(i => new AiArena.Core.Agents.AgentDescriptor("x", "y", "random")).ToList(),
            DateTime.UtcNow, resumed: false);

        await using var db = await arena.Contexts.CreateDbContextAsync();
        Assert.Equal("abc1234", (await db.Matches.SingleAsync()).Version);
        var saved = await db.Versions.SingleAsync();
        Assert.Equal("Better prompt", saved.Subject);
    }

    [Fact]
    public void The_version_file_is_read_and_its_absence_means_dev()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            Assert.Equal(ArenaVersion.Dev, ArenaVersion.Load(folder));
            File.WriteAllText(Path.Combine(folder, ArenaVersion.FileName),
                """{"id":"e3ca224","subject":"Say \"hi\"","committedAt":"2026-12-21T17:17:42+01:00"}""");
            var version = ArenaVersion.Load(folder);
            Assert.Equal(("e3ca224", "Say \"hi\""), (version.Id, version.Subject));
            Assert.Equal(new DateTime(2026, 12, 21, 16, 17, 42, DateTimeKind.Utc), version.CommittedAt);
            File.WriteAllText(Path.Combine(folder, ArenaVersion.FileName), "not json");
            Assert.Equal(ArenaVersion.Dev, ArenaVersion.Load(folder));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
