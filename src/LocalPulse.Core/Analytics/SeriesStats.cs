namespace LocalPulse.Core.Analytics;

/// <summary>Direction of a series across its window, judged conservatively.</summary>
public enum Trend
{
    /// <summary>Too few usable readings to say.</summary>
    Unknown,
    Steady,
    Rising,
    Falling,
}

/// <summary>One reading in a time series. A null value is a gap, never a zero.</summary>
public readonly record struct SeriesPoint(DateTimeOffset Time, double? Value);

/// <summary>
/// Descriptive statistics for one metric over a time window. Only usable (non-null,
/// finite) readings contribute, so a missing reading can never pull an average down
/// or count as "below threshold" (the project's never-turn-missing-into-zero rule).
/// </summary>
public sealed record SeriesStats
{
    /// <summary>The latest reading, or null when the latest point is a gap.</summary>
    public double? Current { get; init; }
    public double? Mean { get; init; }
    public double? Min { get; init; }
    public double? Max { get; init; }

    /// <summary>95th percentile by nearest rank.</summary>
    public double? P95 { get; init; }

    /// <summary>Number of usable readings.</summary>
    public int Count { get; init; }

    /// <summary>Seconds between the first and last point in the window (gaps included).</summary>
    public double SpanSeconds { get; init; }

    /// <summary>Share of usable readings at or above the threshold (0..1), or null with no readings.</summary>
    public double? FractionAbove { get; init; }

    /// <summary>
    /// Approximate time at or above the threshold: <see cref="FractionAbove"/> × span.
    /// Readings are evenly spaced in practice (fast cadence), so this is a fair estimate.
    /// </summary>
    public double SecondsAbove { get; init; }

    public Trend Trend { get; init; }

    public static readonly SeriesStats Empty = new();

    /// <summary>Points that move the mean of the last third by more than this are a trend.</summary>
    public const double TrendDeadband = 5.0;

    /// <summary>
    /// Compute statistics for <paramref name="points"/> (time-ordered). Points older than
    /// <paramref name="since"/> are ignored when it is given.
    /// </summary>
    public static SeriesStats Compute(IReadOnlyList<SeriesPoint> points, double threshold, DateTimeOffset? since = null)
    {
        var window = since is { } s ? points.Where(p => p.Time >= s).ToList() : points.ToList();
        if (window.Count == 0) return Empty;

        var values = window
            .Where(p => p.Value is { } v && double.IsFinite(v))
            .Select(p => p.Value!.Value)
            .ToList();

        double span = window.Count > 1 ? (window[^1].Time - window[0].Time).TotalSeconds : 0;
        double? current = window[^1].Value is { } c && double.IsFinite(c) ? c : null;

        if (values.Count == 0)
            return new SeriesStats { Current = current, SpanSeconds = span, Trend = Trend.Unknown };

        var sorted = values.OrderBy(v => v).ToList();
        int rank = (int)Math.Ceiling(0.95 * sorted.Count); // nearest-rank, 1-based
        double p95 = sorted[Math.Clamp(rank - 1, 0, sorted.Count - 1)];

        double fraction = values.Count(v => v >= threshold) / (double)values.Count;

        return new SeriesStats
        {
            Current = current,
            Mean = values.Average(),
            Min = sorted[0],
            Max = sorted[^1],
            P95 = p95,
            Count = values.Count,
            SpanSeconds = span,
            FractionAbove = fraction,
            SecondsAbove = fraction * span,
            Trend = ComputeTrend(values),
        };
    }

    /// <summary>Compare the mean of the last third with the first third.</summary>
    private static Trend ComputeTrend(List<double> values)
    {
        if (values.Count < 6) return Trend.Unknown;
        int third = values.Count / 3;
        double first = values.Take(third).Average();
        double last = values.Skip(values.Count - third).Average();
        double delta = last - first;
        if (delta > TrendDeadband) return Trend.Rising;
        if (delta < -TrendDeadband) return Trend.Falling;
        return Trend.Steady;
    }
}
