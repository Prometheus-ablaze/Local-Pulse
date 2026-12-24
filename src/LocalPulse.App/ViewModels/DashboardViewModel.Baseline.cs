using System.IO;
using LocalPulse.Core.Baseline;
using LocalPulse.Core.Collection;
using Media = System.Windows.Media;

namespace LocalPulse.App.ViewModels;

/// <summary>One cell of the 7 x 24 "usual pattern" heatmap.</summary>
public sealed record HeatCell(Media.Brush Fill, string Tooltip);

/// <summary>Opt-in hourly history: the "Your usual pattern" card and its heatmap.</summary>
public sealed partial class DashboardViewModel
{
    private static readonly string[] DayNames = { "Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday" };

    /// <summary>Folder for the hourly history; set by the app before <see cref="RecordHistory"/>.</summary>
    public string? BaselineDirectory { get; init; }

    /// <summary>Raised when the user turns the hourly history on or off, so the choice can be saved.</summary>
    public event Action<bool>? RecordHistoryChanged;

    private bool _recordHistory;
    /// <summary>Opt-in. Off by default; nothing is written to disk while it is off.</summary>
    public bool RecordHistory
    {
        get => _recordHistory;
        set
        {
            if (value && BaselineDirectory is null) value = false;
            if (!Set(ref _recordHistory, value)) return;
            if (value) _monitor.EnableBaseline(BaselineDirectory!);
            else _monitor.DisableBaseline();
            RecordHistoryChanged?.Invoke(value);
            UpdateBaseline(_lastSnapshot);
        }
    }

    private string _heatmapMetric = "cpu";
    public string HeatmapMetric
    {
        get => _heatmapMetric;
        set
        {
            if (value is not ("cpu" or "memory") || !Set(ref _heatmapMetric, value)) return;
            Raise(nameof(IsHeatmapCpu)); Raise(nameof(IsHeatmapMemory));
            UpdateBaseline(_lastSnapshot);
        }
    }

    public bool IsHeatmapCpu => HeatmapMetric == "cpu";
    public bool IsHeatmapMemory => HeatmapMetric == "memory";

    private string _baselineStatus = "Off: nothing is recorded.";
    public string BaselineStatus { get => _baselineStatus; private set => Set(ref _baselineStatus, value); }

    private string _baselineSummary = "Turn this on to compare each hour with what is normal for this PC. Hourly averages are kept on this PC for 30 days.";
    public string BaselineSummary { get => _baselineSummary; private set => Set(ref _baselineSummary, value); }

    private bool _baselineIsNotice;
    /// <summary>True when the current hour is outside this PC's normal range.</summary>
    public bool BaselineIsNotice { get => _baselineIsNotice; private set => Set(ref _baselineIsNotice, value); }

    private IReadOnlyList<HeatCell> _heatCells = Array.Empty<HeatCell>();
    public IReadOnlyList<HeatCell> HeatCells { get => _heatCells; private set { if (Set(ref _heatCells, value)) Raise(nameof(HasHeatmap)); } }
    public bool HasHeatmap => HeatCells.Count > 0;

    /// <summary>Delete the stored history. Recording continues afterwards if it was on.</summary>
    public void ClearHistory()
    {
        bool wasOn = RecordHistory;
        _monitor.DisableBaseline(); // saves pending data first, so delete after this
        try
        {
            if (BaselineDirectory is not null)
            {
                var file = Path.Combine(BaselineDirectory, HourlyStore.FileName);
                if (File.Exists(file)) File.Delete(file);
            }
        }
        catch (Exception ex)
        {
            BaselineStatus = $"Could not delete the history: {ex.Message}";
        }
        if (wasOn) _monitor.EnableBaseline(BaselineDirectory!);
        HeatCells = Array.Empty<HeatCell>();
        Refresh();
    }

    private void UpdateBaseline(MonitorSnapshot? snap)
    {
        if (!RecordHistory)
        {
            BaselineStatus = "Off: nothing is recorded.";
            BaselineSummary = "Turn this on to compare each hour with what is normal for this PC. Hourly averages are kept on this PC for 30 days.";
            BaselineIsNotice = false;
            HeatCells = Array.Empty<HeatCell>();
            return;
        }

        var insight = snap?.Baseline;
        if (insight is null)
        {
            BaselineStatus = "Recording on this PC";
            BaselineSummary = "Collecting the first readings…";
            BaselineIsNotice = false;
            HeatCells = Array.Empty<HeatCell>();
            return;
        }

        BaselineStatus = $"Recording on this PC. {insight.HoursRecorded} hours of history so far.";
        BaselineSummary = insight.Summary;
        BaselineIsNotice = insight.Findings.Count > 0;
        HeatCells = BuildCells(HeatmapMetric == "memory" ? insight.MemoryHeatmap : insight.CpuHeatmap);
    }

    private static IReadOnlyList<HeatCell> BuildCells(HeatmapModel map)
    {
        var accent = (System.Windows.Application.Current?.TryFindResource("Pulse") as Media.SolidColorBrush)?.Color
                     ?? Media.Color.FromRgb(0x22, 0x63, 0x43);
        var empty = Media.Brushes.Transparent;
        string label = map.Metric == "memory" ? "Memory use" : "CPU";

        var cells = new List<HeatCell>(7 * 24);
        bool any = false;
        for (int d = 0; d < 7; d++)
            for (int h = 0; h < 24; h++)
            {
                var v = map.Cells[d, h];
                if (v is not { } value)
                {
                    cells.Add(new HeatCell(empty, $"{DayNames[d]} {h:00}:00, no data"));
                    continue;
                }
                any = true;
                byte alpha = (byte)Math.Round(40 + 215 * Math.Clamp(value, 0, 100) / 100.0);
                var brush = new Media.SolidColorBrush(Media.Color.FromArgb(alpha, accent.R, accent.G, accent.B));
                brush.Freeze();
                cells.Add(new HeatCell(brush, $"{DayNames[d]} {h:00}:00, {label} 95th percentile {value:0}%"));
            }
        return any ? cells : Array.Empty<HeatCell>();
    }
}
