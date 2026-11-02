using System.Collections.ObjectModel;
using System.Windows.Media;
using System.Windows.Threading;
using LocalPulse.Core.Collection;
using LocalPulse.Core.Telemetry;

namespace LocalPulse.App.ViewModels;

/// <summary>
/// Drives the dashboard. Polls the <see cref="MonitorService"/> on the UI thread
/// every 3 seconds and updates bound collections in place so the process sort,
/// expanded advice, and metric selection survive each refresh (plan 4.6).
///
/// Pausing stops display updates only; the underlying collectors keep running,
/// matching the original app's "pause display" semantics.
/// </summary>
public sealed class DashboardViewModel : ObservableBase, IDisposable
{
    private readonly MonitorService _monitor;
    private readonly DispatcherTimer _timer;

    public ObservableCollection<ProcessRow> Processes { get; } = new();
    public ObservableCollection<AdviceRow> Advice { get; } = new();
    public ObservableCollection<DriveRow> Drives { get; } = new();

    // ---- top readings ----
    private string _cpuDisplay = "—";
    public string CpuDisplay { get => _cpuDisplay; private set => Set(ref _cpuDisplay, value); }

    private string _memoryDisplay = "—";
    public string MemoryDisplay { get => _memoryDisplay; private set => Set(ref _memoryDisplay, value); }

    private string _memoryDetail = "Reading available RAM";
    public string MemoryDetail { get => _memoryDetail; private set => Set(ref _memoryDetail, value); }

    private string _gpuDisplay = "—";
    public string GpuDisplay { get => _gpuDisplay; private set => Set(ref _gpuDisplay, value); }

    private string _status = "Connecting to your PC…";
    public string Status { get => _status; private set => Set(ref _status, value); }

    private string _updated = "Waiting for the first reading";
    public string Updated { get => _updated; private set => Set(ref _updated, value); }

    private string _hardware = "Loading hardware details…";
    public string Hardware { get => _hardware; private set => Set(ref _hardware, value); }

    private string _warnings = "";
    public string Warnings { get => _warnings; private set => Set(ref _warnings, value); }

    private bool _hasWarnings;
    public bool HasWarnings { get => _hasWarnings; private set => Set(ref _hasWarnings, value); }

    private string _adviceCount = "Observing";
    public string AdviceCount { get => _adviceCount; private set => Set(ref _adviceCount, value); }

    private bool _hasAdvice;
    public bool HasAdvice { get => _hasAdvice; private set => Set(ref _hasAdvice, value); }

    private string _noAdviceTitle = "Getting to know your workload";
    public string NoAdviceTitle { get => _noAdviceTitle; private set => Set(ref _noAdviceTitle, value); }

    private string _noAdviceBody = "Keep using your PC normally. CPU or memory suggestions need at least 30 seconds of readings.";
    public string NoAdviceBody { get => _noAdviceBody; private set => Set(ref _noAdviceBody, value); }

    // ---- chart ----
    private Geometry _chartGeometry = Geometry.Empty;
    public Geometry ChartGeometry { get => _chartGeometry; private set => Set(ref _chartGeometry, value); }

    private string _chartTitle = "CPU usage";
    public string ChartTitle { get => _chartTitle; private set => Set(ref _chartTitle, value); }

    private string _chartCaption = "History builds while the monitor runs";
    public string ChartCaption { get => _chartCaption; private set => Set(ref _chartCaption, value); }

    // ---- controls ----
    private bool _paused;
    public bool Paused
    {
        get => _paused;
        set { if (Set(ref _paused, value)) { Raise(nameof(PauseLabel)); if (!value) Refresh(); } }
    }
    public string PauseLabel => Paused ? "Resume display" : "Pause display";

    private string _selectedMetric = "cpu";
    public string SelectedMetric
    {
        get => _selectedMetric;
        set { if (Set(ref _selectedMetric, value)) { UpdateChart(_lastSnapshot); Raise(nameof(IsCpuSelected)); Raise(nameof(IsMemorySelected)); Raise(nameof(IsGpuSelected)); } }
    }
    public bool IsCpuSelected => SelectedMetric == "cpu";
    public bool IsMemorySelected => SelectedMetric == "memory";
    public bool IsGpuSelected => SelectedMetric == "gpu";

    private bool _expandedProcesses;
    public bool ExpandedProcesses
    {
        get => _expandedProcesses;
        set { if (Set(ref _expandedProcesses, value)) { Raise(nameof(MoreLabel)); UpdateProcesses(_lastSnapshot); } }
    }
    public string MoreLabel => ExpandedProcesses ? "Show fewer processes" : "Show more processes";

    private string _sortKey = "memory";
    public string SortKey { get => _sortKey; set { if (Set(ref _sortKey, value)) UpdateProcesses(_lastSnapshot); } }

    private bool _canExport;
    public bool CanExport { get => _canExport; private set => Set(ref _canExport, value); }

    private MonitorSnapshot? _lastSnapshot;
    public MonitorSnapshot? LastSnapshot => _lastSnapshot;

    public DashboardViewModel(MonitorService monitor, string initialMetric)
    {
        _monitor = monitor;
        _selectedMetric = initialMetric is "cpu" or "memory" or "gpu" ? initialMetric : "cpu";
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _timer.Tick += (_, _) => Refresh();
    }

    public void Start()
    {
        Refresh();
        _timer.Start();
    }

    public void Refresh()
    {
        if (Paused) return;
        var snap = _monitor.GetSnapshot();
        _lastSnapshot = snap;
        UpdateReadings(snap);
        UpdateChart(snap);
        UpdateProcesses(snap);
        UpdateAdvice(snap);
        UpdateDrives(snap);
        CanExport = true;
    }

    private static string Percent(double? v) => v is { } x ? $"{x:0}%" : "—";
    private static string Gib(double bytes) => $"{bytes / 1073741824.0:0.0} GiB";

    private void UpdateReadings(MonitorSnapshot snap)
    {
        var last = snap.History.Count > 0 ? snap.History[^1] : null;

        CpuDisplay = Percent(last?.Cpu.IsUsable == true ? last.Cpu.Value : null);
        MemoryDisplay = Percent(last?.MemoryPercent.IsUsable == true ? last.MemoryPercent.Value : null);
        GpuDisplay = Percent(snap.DetailsFresh && snap.Details?.Gpu.IsUsable == true ? snap.Details.Gpu.Value : null);

        MemoryDetail = last?.FreeMemory.IsUsable == true
            ? $"{Gib(last.FreeMemory.Value!.Value)} available"
            : "Reading available RAM";

        if (last is not null)
            Updated = $"Read at {last.Time.LocalDateTime:T}";

        var gpus = snap.Details?.Hardware.Gpus ?? Array.Empty<string>();
        Hardware = string.Join(" · ",
            new[] { snap.CpuModel, $"{snap.LogicalProcessors} logical processors" }.Concat(gpus));

        var warns = new List<string>();
        if (!string.IsNullOrEmpty(snap.CollectorError)) warns.Add(snap.CollectorError!);
        if (snap.Details is not null && !snap.DetailsFresh)
            warns.Add("Windows detail readings are stale. They will refresh shortly.");
        Warnings = string.Join(" · ", warns);
        HasWarnings = warns.Count > 0;

        Status = Paused
            ? "Display paused · collection continues"
            : snap.DetailsFresh ? "Monitoring this PC" : "Monitoring CPU & RAM · waiting for Windows details";
    }

    private double DurationSeconds(MonitorSnapshot snap)
        => snap.History.Count > 1 ? (snap.History[^1].Time - snap.History[0].Time).TotalSeconds : 0;

    private Metric SelectMetric(SystemSample s, MonitorSnapshot snap) => SelectedMetric switch
    {
        "memory" => s.MemoryPercent,
        "gpu" => s.Gpu,
        _ => s.Cpu,
    };

    private void UpdateChart(MonitorSnapshot? snap)
    {
        ChartTitle = SelectedMetric switch
        {
            "memory" => "Memory usage",
            "gpu" => "Busiest GPU engine",
            _ => "CPU usage",
        };

        if (snap is null || snap.History.Count == 0)
        {
            ChartGeometry = Geometry.Empty;
            ChartCaption = "No readings available for this resource";
            return;
        }

        // For the chart, GPU history lives on the detail snapshot, not per-sample;
        // CPU/memory are per-sample. We plot CPU/memory from history; GPU uses the
        // latest detail value as a flat current reading when history lacks it.
        var geometry = new StreamGeometry();
        var values = new List<double>();
        double end = snap.History[^1].Time.ToUnixTimeMilliseconds();

        using (var ctx = geometry.Open())
        {
            bool started = false;
            foreach (var s in snap.History)
            {
                var m = SelectMetric(s, snap);
                double? value = m.IsUsable ? m.Value : null;

                // GPU is not stored per-sample; approximate using the fresh detail value
                // only for the latest point so the chart is honest about gaps.
                if (SelectedMetric == "gpu")
                    value = null; // handled below via caption; no misleading line

                if (value is not { } v) { started = false; continue; }
                values.Add(v);
                double x = 600 * (1 - (end - s.Time.ToUnixTimeMilliseconds()) / 360000.0);
                double y = 179 - Math.Clamp(v, 0, 100) * 1.78;
                var pt = new System.Windows.Point(x, y);
                if (!started) { ctx.BeginFigure(pt, false, false); started = true; }
                else ctx.LineTo(pt, true, false);
            }
        }
        geometry.Freeze();

        if (SelectedMetric == "gpu")
        {
            var gpu = snap.DetailsFresh && snap.Details?.Gpu.IsUsable == true ? snap.Details.Gpu.Value : null;
            ChartGeometry = Geometry.Empty;
            ChartCaption = gpu is { } g
                ? $"Current {g:0}% · GPU history is not charted (sampled on the slow cadence)"
                : "GPU reading unavailable";
            return;
        }

        ChartGeometry = geometry;
        if (values.Count == 0)
        {
            ChartCaption = "No readings available for this resource";
        }
        else
        {
            var latestMetric = SelectMetric(snap.History[^1], snap);
            string current = latestMetric.IsUsable ? $"Current {latestMetric.Value:0}%" : "Current reading unavailable";
            ChartCaption = $"{current} · peak {values.Max():0}%";
        }
    }

    private void UpdateProcesses(MonitorSnapshot? snap)
    {
        bool fresh = snap?.DetailsFresh == true;
        var source = fresh ? (snap!.Details!.Processes) : Array.Empty<ProcessSample>();

        // Sort by selected key (nulls last), then take the visible count.
        IEnumerable<ProcessSample> ordered = SortKey == "cpu"
            ? source.OrderByDescending(p => p.Cpu.IsUsable ? p.Cpu.Value : -1)
            : source.OrderByDescending(p => p.WorkingSet.IsUsable ? p.WorkingSet.Value : -1);

        var top = ordered.Take(ExpandedProcesses ? 40 : 8).ToList();

        // Update in place keyed by identity, so rows aren't recreated each tick.
        var byKey = Processes.ToDictionary(r => r.IdentityKey);
        var keep = new HashSet<string>();
        for (int i = 0; i < top.Count; i++)
        {
            var s = top[i];
            keep.Add(s.IdentityKey);
            if (!byKey.TryGetValue(s.IdentityKey, out var row))
            {
                row = new ProcessRow(s.IdentityKey);
                row.UpdateFrom(s);
                if (i < Processes.Count) Processes.Insert(i, row); else Processes.Add(row);
            }
            else
            {
                row.UpdateFrom(s);
                int currentIndex = Processes.IndexOf(row);
                if (currentIndex != i && i < Processes.Count) Processes.Move(currentIndex, i);
            }
        }
        // Remove rows no longer in the visible set.
        for (int i = Processes.Count - 1; i >= 0; i--)
            if (!keep.Contains(Processes[i].IdentityKey)) Processes.RemoveAt(i);
    }

    private void UpdateAdvice(MonitorSnapshot snap)
    {
        double duration = DurationSeconds(snap);
        AdviceCount = snap.Advice.Count > 0 ? $"{snap.Advice.Count} to review"
            : duration < 30 ? "Observing" : "No flags";
        HasAdvice = snap.Advice.Count > 0;

        NoAdviceTitle = duration < 30 ? "Getting to know your workload" : "No sustained pressure flagged";
        NoAdviceBody = duration < 30
            ? "Keep using your PC normally. We need at least 30 seconds of readings before making CPU or memory suggestions."
            : "No CPU, memory, or available disk-space readings currently cross our suggestion thresholds. That is not a full health check.";

        var byId = Advice.ToDictionary(a => a.Id);
        var keep = new HashSet<string>();
        for (int i = 0; i < snap.Advice.Count; i++)
        {
            var r = snap.Advice[i];
            keep.Add(r.Id);
            if (!byId.TryGetValue(r.Id, out var row))
            {
                row = new AdviceRow(r.Id);
                row.UpdateFrom(r);
                if (i < Advice.Count) Advice.Insert(i, row); else Advice.Add(row);
            }
            else
            {
                row.UpdateFrom(r);
            }
        }
        for (int i = Advice.Count - 1; i >= 0; i--)
            if (!keep.Contains(Advice[i].Id)) Advice.RemoveAt(i);
    }

    private void UpdateDrives(MonitorSnapshot snap)
    {
        if (!snap.DetailsFresh || snap.Details?.Drives is not { Count: > 0 } drives)
        {
            Drives.Clear();
            return;
        }

        var byName = Drives.ToDictionary(d => d.Name);
        var keep = new HashSet<string>();
        foreach (var d in drives)
        {
            keep.Add(d.Name);
            if (!byName.TryGetValue(d.Name, out var row))
            {
                row = new DriveRow(d.Name);
                Drives.Add(row);
            }
            row.Total = d.Total;
            row.Free = d.Free;
        }
        for (int i = Drives.Count - 1; i >= 0; i--)
            if (!keep.Contains(Drives[i].Name)) Drives.RemoveAt(i);
    }

    public void Dispose() => _timer.Stop();
}
