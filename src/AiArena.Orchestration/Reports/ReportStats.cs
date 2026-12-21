namespace AiArena.Orchestration.Reports;

/// <summary>
/// How a figure moved from one period (or version) to the next. Better and Worse for figures with
/// a good direction; Up and Down for those without (a style); Stable when the difference may be
/// chance; Unknown when there is too little data on either side to say.
/// </summary>
public enum Trend
{
    Unknown,
    Stable,
    Better,
    Worse,
    Up,
    Down,
}

/// <summary>Direction in which a figure is good.</summary>
public enum Polarity
{
    LowerIsBetter,
    HigherIsBetter,
    Neutral,
}

/// <summary>
/// The tests behind the arrows of the reports: a difference is shown as a change only when
/// chance explains it badly (about 95 % confidence), and only with enough data on both sides.
/// </summary>
public static class ReportStats
{
    /// <summary>Occasions needed on each side to compare two rates.</summary>
    public const int MinOccasions = 30;

    /// <summary>Samples (seats, matches) needed on each side to compare two averages.</summary>
    public const int MinSamples = 10;

    private const double Z95 = 1.96;

    /// <summary>Wilson 95 % interval of a rate of <paramref name="k"/> out of <paramref name="n"/>: honest with few data and near 0 or 1.</summary>
    public static (double Low, double High) Wilson(double k, int n)
    {
        if (n <= 0)
            return (0, 1);
        var p = Math.Clamp(k / n, 0, 1);
        var z2 = Z95 * Z95;
        var centre = (p + z2 / (2 * n)) / (1 + z2 / n);
        var half = Z95 * Math.Sqrt(p * (1 - p) / n + z2 / (4.0 * n * n)) / (1 + z2 / n);
        return (Math.Max(0, centre - half), Math.Min(1, centre + half));
    }

    /// <summary>Two rates, before (k1 of n1) and now (k2 of n2): two-proportion z-test.</summary>
    public static Trend CompareRates(double k1, int n1, double k2, int n2, Polarity polarity)
    {
        if (n1 < MinOccasions || n2 < MinOccasions)
            return Trend.Unknown;
        var p1 = Math.Clamp(k1 / n1, 0, 1);
        var p2 = Math.Clamp(k2 / n2, 0, 1);
        var pooled = (k1 + k2) / (n1 + n2);
        var se = Math.Sqrt(pooled * (1 - pooled) * (1.0 / n1 + 1.0 / n2));
        if (se == 0)
            return p1 == p2 ? Trend.Stable : Direction(p2 - p1, polarity);
        return Math.Abs((p2 - p1) / se) >= Z95 ? Direction(p2 - p1, polarity) : Trend.Stable;
    }

    /// <summary>Two averages of samples, before and now: Welch's t-test (normal approximation).</summary>
    public static Trend CompareMeans(IReadOnlyCollection<double> before, IReadOnlyCollection<double> now, Polarity polarity)
    {
        if (before.Count < MinSamples || now.Count < MinSamples)
            return Trend.Unknown;
        var (m1, v1) = MeanVariance(before);
        var (m2, v2) = MeanVariance(now);
        var se = Math.Sqrt(v1 / before.Count + v2 / now.Count);
        if (se == 0)
            return m1 == m2 ? Trend.Stable : Direction(m2 - m1, polarity);
        return Math.Abs((m2 - m1) / se) >= Z95 ? Direction(m2 - m1, polarity) : Trend.Stable;
    }

    public static (double Mean, double Variance) MeanVariance(IReadOnlyCollection<double> values)
    {
        if (values.Count == 0)
            return (0, 0);
        var mean = values.Average();
        var variance = values.Count < 2 ? 0 : values.Sum(v => (v - mean) * (v - mean)) / (values.Count - 1);
        return (mean, variance);
    }

    private static Trend Direction(double delta, Polarity polarity) => polarity switch
    {
        Polarity.LowerIsBetter => delta < 0 ? Trend.Better : Trend.Worse,
        Polarity.HigherIsBetter => delta > 0 ? Trend.Better : Trend.Worse,
        _ => delta > 0 ? Trend.Up : Trend.Down,
    };
}
