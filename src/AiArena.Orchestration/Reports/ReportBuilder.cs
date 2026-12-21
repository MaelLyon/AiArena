using AiArena.Core.Matches;
using AiArena.Orchestration.Persistence;

namespace AiArena.Orchestration.Reports;

// ---- What a report is made from --------------------------------------------------------------

public sealed record ReportSeat(string Model, string? Role, bool? Won, decimal CostUsd, IReadOnlyDictionary<string, BehaviorTally> Behavior)
{
    public bool Simulated => Model == MatchStore.SimulatedModel;
}

public sealed record ReportMatch(Guid Id, long Number, DateTime EndedAt, string? Version, decimal CostUsd, int Decisions, IReadOnlyList<ReportSeat> Seats)
{
    public bool HasAi => Seats.Any(s => !s.Simulated);
}

/// <summary>One answer to a frozen scenario.</summary>
public sealed record ReportTrial(DateTime At, string Model, bool Passed, string? Version);

public sealed record ReportVersion(string Id, string? Subject, DateTime? CommittedAt, DateTime FirstSeenAt);

/// <param name="Matches">Completed matches from <paramref name="PreviousFrom"/> to <paramref name="To"/>.</param>
/// <param name="Trials">Scenario answers of the period and, for comparison, of the one before (or of the last run before it).</param>
/// <param name="Mistakes">Behaviour indicators that are plain mistakes, all games together.</param>
public sealed record ReportInput(
    DateTime From,
    DateTime To,
    DateTime PreviousFrom,
    IReadOnlyList<ReportMatch> Matches,
    IReadOnlyList<ReportTrial> Trials,
    IReadOnlyList<ReportTrial> PreviousTrials,
    IReadOnlyList<ReportVersion> Versions,
    IReadOnlySet<string> Mistakes);

// ---- What a report says -----------------------------------------------------------------------

/// <summary>
/// A key figure, now and before, with what the test says of the difference. Rates are 0–1;
/// latency in milliseconds per decision; cost in dollars per match.
/// </summary>
/// <param name="Count">Occasions (rates) or samples (averages) it rests on now.</param>
/// <param name="Low">Low end of the 95 % interval of a rate; null for averages.</param>
public sealed record Figure(
    string Key, Polarity Polarity, double? Value, double? Previous, int Count, int PreviousCount, Trend Trend, double? Low = null, double? High = null);

public sealed record ModelLine(
    string Model,
    bool Simulated,
    int Games,
    int Wins,
    double? WinRate,
    double? Low,
    double? High,
    double? PreviousWinRate,
    int PreviousGames,
    Trend Trend,
    double? MistakeRate,
    double? InvalidRate,
    double? LatencyMs,
    decimal CostUsd,
    double? ScenarioRate,
    int ScenarioTrials);

/// <summary>A version of the code that played in the period, against the one before it.</summary>
/// <param name="Previous">The version it is compared with; null for the first one known.</param>
/// <param name="Figures">Its figures over every match it played in the two periods, against <paramref name="Previous"/>'s.</param>
public sealed record VersionLine(
    string Id, string? Subject, DateTime? CommittedAt, DateTime FirstMatchAt, DateTime LastMatchAt, int Matches, string? Previous, IReadOnlyList<Figure> Figures);

/// <summary>One day or one week of the period.</summary>
public sealed record SeriesPoint(DateTime Start, int Matches, decimal CostUsd, double? MistakeRate, double? InvalidRate, double? LatencyMs, double? ScenarioRate);

public sealed record BehaviorChange(string Key, bool Mistake, double? Rate, double? PreviousRate, int Opportunities, int PreviousOpportunities, Trend Trend);

/// <summary>
/// A key point found by rules. Its text is written by the page from these fields, so that it
/// reads in the page's language with the games' own labels.
/// </summary>
/// <param name="Kind">figure, version, behavior, best_model, few_data, no_scenarios.</param>
/// <param name="Tone">good, bad, info or warn.</param>
public sealed record Highlight(
    string Kind, string Tone, string? Key = null, string? Model = null, string? Version = null, double? Value = null, double? Previous = null, int? Count = null);

public sealed record ReportData(
    DateTime From,
    DateTime To,
    DateTime PreviousFrom,
    int Matches,
    int PreviousMatches,
    int Decisions,
    decimal CostUsd,
    decimal PreviousCostUsd,
    IReadOnlyList<Figure> Figures,
    IReadOnlyList<ModelLine> Models,
    IReadOnlyList<VersionLine> Versions,
    string SeriesStep,
    IReadOnlyList<SeriesPoint> Series,
    IReadOnlyList<BehaviorChange> Behavior,
    IReadOnlyList<Highlight> Highlights)
{
    /// <summary>Layout of the saved data; a report keeps the layout it was made with.</summary>
    public const int Format = 1;
}

/// <summary>
/// Computes a report from the data of its period and the one before. Pure: same input, same
/// report. Figures about the project (mistakes, invalid replies, latency, cost) count the AI
/// seats only; the simulated player ("random") appears among the models as a baseline.
/// </summary>
public static class ReportBuilder
{
    public const string Mistakes = "mistakes";
    public const string Invalid = "invalid";
    public const string Fallback = "fallback";
    public const string Scenarios = "scenarios";
    public const string Latency = "latency";
    public const string Cost = "cost";

    /// <summary>Below this, a period has too few matches to say much: the report says so.</summary>
    public const int FewMatches = 10;

    private static readonly (string Key, Polarity Polarity)[] Definitions =
    [
        (Mistakes, Polarity.LowerIsBetter),
        (Invalid, Polarity.LowerIsBetter),
        (Fallback, Polarity.LowerIsBetter),
        (Scenarios, Polarity.HigherIsBetter),
        (Latency, Polarity.LowerIsBetter),
        (Cost, Polarity.LowerIsBetter),
    ];

    /// <summary>A figure measured on some matches and answers: a rate (hits of count) or an average of samples.</summary>
    private sealed record Measure(double Hits, int Count, IReadOnlyList<double>? Samples)
    {
        public double? Value => Samples is { } s ? (s.Count == 0 ? null : s.Average()) : Count == 0 ? null : Hits / Count;
        public int Size => Samples?.Count ?? Count;
    }

    public static ReportData Build(ReportInput input)
    {
        var now = input.Matches.Where(m => m.EndedAt >= input.From && m.EndedAt < input.To).ToList();
        var before = input.Matches.Where(m => m.EndedAt >= input.PreviousFrom && m.EndedAt < input.From).ToList();

        var figures = Compare(Measures(now, input.Trials, input.Mistakes), Measures(before, input.PreviousTrials, input.Mistakes));
        var models = Models(now, before, input);
        var versions = Versions(input);
        var (step, series) = Series(now, input);
        var behavior = Behavior(now, before, input.Mistakes);

        return new ReportData(
            input.From, input.To, input.PreviousFrom,
            now.Count, before.Count, now.Sum(m => m.Decisions),
            now.Sum(m => m.CostUsd), before.Sum(m => m.CostUsd),
            figures, models, versions, step, series, behavior,
            Highlights(now, figures, models, versions, behavior, input));
    }

    private static IEnumerable<ReportSeat> AiSeats(IEnumerable<ReportMatch> matches) => matches.SelectMany(m => m.Seats).Where(s => !s.Simulated);

    private static (double Value, int Opportunities) Pool(IEnumerable<ReportSeat> seats, Func<string, bool> keys)
    {
        double value = 0;
        var opportunities = 0;
        foreach (var seat in seats)
        foreach (var (key, tally) in seat.Behavior)
            if (keys(key))
            {
                value += tally.Value;
                opportunities += tally.Opportunities;
            }
        return (value, opportunities);
    }

    private static Dictionary<string, Measure> Measures(IReadOnlyList<ReportMatch> matches, IReadOnlyList<ReportTrial> trials, IReadOnlySet<string> mistakes)
    {
        var seats = AiSeats(matches).ToList();
        Measure Rate(Func<string, bool> keys)
        {
            var (value, opportunities) = Pool(seats, keys);
            return new Measure(value, opportunities, null);
        }
        var latency = seats
            .Select(s => s.Behavior.GetValueOrDefault(DecisionMetrics.LatencyMs))
            .Where(t => t is { Opportunities: > 0 })
            .Select(t => t!.Value / t.Opportunities)
            .ToList();
        return new Dictionary<string, Measure>
        {
            [Mistakes] = Rate(mistakes.Contains),
            [Invalid] = Rate(k => k == DecisionMetrics.InvalidReply),
            [Fallback] = Rate(k => k == DecisionMetrics.Fallback),
            [Scenarios] = new(trials.Count(t => t.Passed), trials.Count, null),
            [Latency] = new(0, 0, latency),
            [Cost] = new(0, 0, matches.Where(m => m.HasAi).Select(m => (double)m.CostUsd).ToList()),
        };
    }

    private static IReadOnlyList<Figure> Compare(Dictionary<string, Measure> now, Dictionary<string, Measure> before) =>
        Definitions.Select(d =>
        {
            var (a, b) = (now[d.Key], before[d.Key]);
            var trend = a.Samples is null
                ? ReportStats.CompareRates(b.Hits, b.Count, a.Hits, a.Count, d.Polarity)
                : ReportStats.CompareMeans(b.Samples!, a.Samples, d.Polarity);
            (double Low, double High)? interval = a.Samples is null && a.Count > 0 ? ReportStats.Wilson(a.Hits, a.Count) : null;
            return new Figure(d.Key, d.Polarity, a.Value, b.Value, a.Size, b.Size, trend, interval?.Low, interval?.High);
        }).ToList();

    private static IReadOnlyList<ModelLine> Models(IReadOnlyList<ReportMatch> now, IReadOnlyList<ReportMatch> before, ReportInput input)
    {
        var seatsNow = now.SelectMany(m => m.Seats).ToList();
        var seatsBefore = before.SelectMany(m => m.Seats).ToList();
        var names = seatsNow.Select(s => s.Model).Concat(input.Trials.Select(t => t.Model)).Distinct();
        return names.Select(model =>
        {
            var mine = seatsNow.Where(s => s.Model == model).ToList();
            var old = seatsBefore.Where(s => s.Model == model).ToList();
            var wins = mine.Count(s => s.Won == true);
            var oldWins = old.Count(s => s.Won == true);
            var interval = mine.Count > 0 ? ReportStats.Wilson(wins, mine.Count) : ((double, double)?)null;
            double? Rate(Func<string, bool> keys)
            {
                var (value, opportunities) = Pool(mine, keys);
                return opportunities == 0 ? null : value / opportunities;
            }
            var trials = input.Trials.Where(t => t.Model == model).ToList();
            return new ModelLine(
                model, model == MatchStore.SimulatedModel, mine.Count, wins,
                mine.Count == 0 ? null : (double)wins / mine.Count, interval?.Item1, interval?.Item2,
                old.Count == 0 ? null : (double)oldWins / old.Count, old.Count,
                ReportStats.CompareRates(oldWins, old.Count, wins, mine.Count, Polarity.HigherIsBetter),
                Rate(input.Mistakes.Contains), Rate(k => k == DecisionMetrics.InvalidReply), Rate(k => k == DecisionMetrics.LatencyMs),
                mine.Sum(s => s.CostUsd),
                trials.Count == 0 ? null : (double)trials.Count(t => t.Passed) / trials.Count, trials.Count);
        })
        .OrderBy(m => m.Simulated).ThenByDescending(m => m.WinRate ?? -1).ThenByDescending(m => m.Games).ThenBy(m => m.Model)
        .ToList();
    }

    /// <summary>
    /// The versions that played in the period, in the order they first played, each against the
    /// one that played before it (possibly in the previous period).
    /// </summary>
    private static IReadOnlyList<VersionLine> Versions(ReportInput input)
    {
        static string Id(string? version) => version ?? "?";
        var ai = input.Matches.Where(m => m.HasAi).OrderBy(m => m.EndedAt).ToList();
        var trials = input.Trials.Concat(input.PreviousTrials).ToList();
        var order = ai.Select(m => Id(m.Version)).Distinct().ToList();
        var lines = new List<VersionLine>();
        for (var i = 0; i < order.Count; i++)
        {
            var matches = ai.Where(m => Id(m.Version) == order[i]).ToList();
            if (!matches.Any(m => m.EndedAt >= input.From))
                continue;
            var previous = i > 0 ? order[i - 1] : null;
            var mine = Measures(matches, trials.Where(t => Id(t.Version) == order[i]).ToList(), input.Mistakes);
            var theirs = previous is null
                ? Measures([], [], input.Mistakes)
                : Measures(ai.Where(m => Id(m.Version) == previous).ToList(), trials.Where(t => Id(t.Version) == previous).ToList(), input.Mistakes);
            var known = input.Versions.FirstOrDefault(v => v.Id == order[i]);
            lines.Add(new VersionLine(order[i], known?.Subject, known?.CommittedAt, matches[0].EndedAt, matches[^1].EndedAt, matches.Count,
                previous, Compare(mine, theirs)));
        }
        return lines;
    }

    private static (string Step, IReadOnlyList<SeriesPoint> Points) Series(IReadOnlyList<ReportMatch> now, ReportInput input)
    {
        var span = input.To - input.From;
        var step = span <= TimeSpan.FromDays(14) ? TimeSpan.FromDays(1) : TimeSpan.FromDays(7);
        var points = new List<SeriesPoint>();
        for (var start = input.From; start < input.To; start += step)
        {
            var end = start + step < input.To ? start + step : input.To;
            var matches = now.Where(m => m.EndedAt >= start && m.EndedAt < end).ToList();
            var m = Measures(matches, input.Trials.Where(t => t.At >= start && t.At < end).ToList(), input.Mistakes);
            points.Add(new SeriesPoint(start, matches.Count, matches.Sum(x => x.CostUsd),
                m[Mistakes].Value, m[Invalid].Value, LatencyOf(matches), m[Scenarios].Value));
        }
        return (step.TotalDays == 1 ? "day" : "week", points);
    }

    /// <summary>Latency per decision over all AI decisions (pooled, not per seat).</summary>
    private static double? LatencyOf(IEnumerable<ReportMatch> matches)
    {
        var (value, opportunities) = Pool(AiSeats(matches), k => k == DecisionMetrics.LatencyMs);
        return opportunities == 0 ? null : value / opportunities;
    }

    private static IReadOnlyList<BehaviorChange> Behavior(IReadOnlyList<ReportMatch> now, IReadOnlyList<ReportMatch> before, IReadOnlySet<string> mistakes)
    {
        var seatsNow = AiSeats(now).ToList();
        var seatsBefore = AiSeats(before).ToList();
        var keys = seatsNow.Concat(seatsBefore).SelectMany(s => s.Behavior.Keys).Distinct()
            .Where(k => !DecisionMetrics.Keys.Contains(k));
        return keys.Select(key =>
            {
                var (v1, n1) = Pool(seatsBefore, k => k == key);
                var (v2, n2) = Pool(seatsNow, k => k == key);
                var mistake = mistakes.Contains(key);
                return new BehaviorChange(key, mistake, n2 == 0 ? null : v2 / n2, n1 == 0 ? null : v1 / n1, n2, n1,
                    ReportStats.CompareRates(v1, n1, v2, n2, mistake ? Polarity.LowerIsBetter : Polarity.Neutral));
            })
            .Where(b => b.Opportunities > 0 || b.PreviousOpportunities > 0)
            .OrderBy(b => Moved(b.Trend) ? 0 : 1).ThenBy(b => b.Mistake ? 0 : 1).ThenBy(b => b.Key, StringComparer.Ordinal)
            .ToList();
    }

    private static bool Moved(Trend trend) => trend is Trend.Better or Trend.Worse or Trend.Up or Trend.Down;

    private static string Tone(Trend trend) => trend switch
    {
        Trend.Better => "good",
        Trend.Worse => "bad",
        _ => "info",
    };

    /// <summary>The few things worth reading first: data warnings, what versions changed, what moved, who leads.</summary>
    private static IReadOnlyList<Highlight> Highlights(IReadOnlyList<ReportMatch> now, IReadOnlyList<Figure> figures, IReadOnlyList<ModelLine> models,
        IReadOnlyList<VersionLine> versions, IReadOnlyList<BehaviorChange> behavior, ReportInput input)
    {
        var list = new List<Highlight>();
        var ai = now.Count(m => m.HasAi);
        if (ai < FewMatches)
            list.Add(new Highlight("few_data", "warn", Count: ai));

        foreach (var version in versions.Where(v => v.Previous is not null))
        foreach (var figure in version.Figures.Where(f => Moved(f.Trend)))
            list.Add(new Highlight("version", Tone(figure.Trend), figure.Key, Version: version.Id, Value: figure.Value, Previous: figure.Previous));

        foreach (var figure in figures.Where(f => Moved(f.Trend)))
            list.Add(new Highlight("figure", Tone(figure.Trend), figure.Key, Value: figure.Value, Previous: figure.Previous));

        foreach (var change in behavior.Where(b => Moved(b.Trend)).Take(3))
            list.Add(new Highlight("behavior", Tone(change.Trend), change.Key, Value: change.Rate, Previous: change.PreviousRate));

        // The leader, if its lead is more than chance: its interval does not reach the next one's.
        var ranked = models.Where(m => !m.Simulated && m.Games >= FewMatches && m.WinRate is not null).ToList();
        if (ranked.Count >= 2 && ranked[0].Low > ranked[1].High)
            list.Add(new Highlight("best_model", "good", Model: ranked[0].Model, Value: ranked[0].WinRate, Count: ranked[0].Games));
        else if (ranked.Count >= 2)
            list.Add(new Highlight("best_model", "info", Model: ranked[0].Model, Value: ranked[0].WinRate, Count: ranked[0].Games));

        if (input.Trials.Count == 0)
            list.Add(new Highlight("no_scenarios", "info"));
        return list;
    }
}
