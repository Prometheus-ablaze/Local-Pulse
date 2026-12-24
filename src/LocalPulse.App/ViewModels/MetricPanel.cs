using LocalPulse.App.Controls;
using LocalPulse.Core.Analysis;

namespace LocalPulse.App.ViewModels;

/// <summary>
/// One row of the Overview's small multiples: a resource's live reading, its strip
/// chart over the selected window, and the window statistics an advanced user wants
/// beside it (average, 95th percentile, peak, time above the suggestion threshold).
/// </summary>
public sealed class MetricPanel : ObservableBase
{
    public string Title { get; }
    public string Unit { get; }
    public double Threshold { get; }

    /// <summary>Scale maximum; NaN lets the chart pick one from the data.</summary>
    public double Maximum { get; }

    private string _subtitle;
    public string Subtitle { get => _subtitle; set => Set(ref _subtitle, value); }

    private string _current = Format.Missing;
    public string Current { get => _current; private set => Set(ref _current, value); }

    private bool _isAbove;
    /// <summary>The latest reading is at or above the threshold.</summary>
    public bool IsAbove { get => _isAbove; private set => Set(ref _isAbove, value); }

    private IReadOnlyList<ChartPoint> _points = Array.Empty<ChartPoint>();
    public IReadOnlyList<ChartPoint> Points { get => _points; private set => Set(ref _points, value); }

    private IReadOnlyList<ChartMark> _marks = Array.Empty<ChartMark>();
    /// <summary>Events to flag along the top of the chart.</summary>
    public IReadOnlyList<ChartMark> Marks { get => _marks; set => Set(ref _marks, value); }

    private string _mean = Format.Missing;
    public string Mean { get => _mean; private set => Set(ref _mean, value); }

    private string _p95 = Format.Missing;
    public string P95 { get => _p95; private set => Set(ref _p95, value); }

    private string _peak = Format.Missing;
    public string Peak { get => _peak; private set => Set(ref _peak, value); }

    private string _above = Format.Missing;
    public string Above { get => _above; private set => Set(ref _above, value); }

    private string _trend = "";
    public string Trend { get => _trend; private set => Set(ref _trend, value); }

    private bool _showTimeAxis;
    public bool ShowTimeAxis { get => _showTimeAxis; set => Set(ref _showTimeAxis, value); }

    private SeriesStats _stats = SeriesStats.Empty;
    public SeriesStats Stats => _stats;

    public bool HasThreshold => !double.IsNaN(Threshold);

    public MetricPanel(string title, string subtitle, string unit = "%", double threshold = 85, double maximum = 100)
    {
        Title = title;
        _subtitle = subtitle;
        Unit = unit;
        Threshold = threshold;
        Maximum = maximum;
    }

    /// <summary>Recompute everything from a full series, trimmed to the window ending at <paramref name="now"/>.</summary>
    public void Update(IReadOnlyList<SeriesPoint> series, DateTimeOffset now, double windowSeconds)
    {
        var since = now.AddSeconds(-windowSeconds);
        var stats = SeriesStats.Compute(series, double.IsNaN(Threshold) ? double.MaxValue : Threshold, since);
        _stats = stats;

        Points = series
            .Where(p => p.Time >= since)
            .Select(p => new ChartPoint(Math.Max(0, (now - p.Time).TotalSeconds), p.Value))
            .ToList();

        const string fmt = "0";
        Current = Show(stats.Current, fmt);
        IsAbove = HasThreshold && stats.Current is { } c && c >= Threshold;
        Mean = Show(stats.Mean, fmt);
        P95 = Show(stats.P95, fmt);
        Peak = Show(stats.Max, fmt);
        Above = !HasThreshold ? "" : stats.Count == 0 ? Format.Missing : Format.Duration(stats.SecondsAbove);
        Trend = stats.Trend switch
        {
            Core.Analysis.Trend.Rising => "Rising",
            Core.Analysis.Trend.Falling => "Falling",
            Core.Analysis.Trend.Steady => "Steady",
            _ => "",
        };
    }

    private string Show(double? v, string fmt) => v is { } x ? x.ToString(fmt) + Unit : Format.Missing;
}
