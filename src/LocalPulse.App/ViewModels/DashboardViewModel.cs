using System.Collections.ObjectModel;
using System.Windows.Media;
using System.Windows.Threading;
using LocalPulse.Core.Analysis;
using LocalPulse.Core.Attribution;
using LocalPulse.Core.Collection;
using LocalPulse.Core.Experiments;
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
public sealed partial class DashboardViewModel : ObservableBase, IDisposable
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

    // ---- bottleneck verdict (T9a/T9b, T16) ----
    private string _verdictHeadline = "Still gathering readings…";
    public string VerdictHeadline { get => _verdictHeadline; private set => Set(ref _verdictHeadline, value); }

    private string _verdictLabel = "Gathering";
    public string VerdictLabel { get => _verdictLabel; private set => Set(ref _verdictLabel, value); }

    private string _verdictSince = "";
    public string VerdictSince { get => _verdictSince; private set => Set(ref _verdictSince, value); }

    private IReadOnlyList<string> _verdictEvidence = Array.Empty<string>();
    public IReadOnlyList<string> VerdictEvidence { get => _verdictEvidence; private set => Set(ref _verdictEvidence, value); }

    private string _summaryText = "";
    public string SummaryText { get => _summaryText; private set { if (Set(ref _summaryText, value)) Raise(nameof(HasSummary)); } }
    public bool HasSummary => !string.IsNullOrWhiteSpace(SummaryText);

    private bool _verdictIsNotice;
    /// <summary>True when the verdict names a bottleneck (shown with the amber notice colour).</summary>
    public bool VerdictIsNotice { get => _verdictIsNotice; private set => Set(ref _verdictIsNotice, value); }

    /// <summary>Verdict state for the tray tint; null while no verdict is available.</summary>
    public BottleneckState? VerdictState { get; private set; }

    /// <summary>Raised after each display refresh so the tray can follow the verdict.</summary>
    public event Action? Refreshed;

    // ---- blame strip (T11) ----
    private Geometry _spikeGeometry = Geometry.Empty;
    public Geometry SpikeGeometry { get => _spikeGeometry; private set => Set(ref _spikeGeometry, value); }

    private IReadOnlyList<string> _spikeLines = Array.Empty<string>();
    public IReadOnlyList<string> SpikeLines { get => _spikeLines; private set { if (Set(ref _spikeLines, value)) Raise(nameof(HasSpikes)); } }
    public bool HasSpikes => SpikeLines.Count > 0;

    // ---- receipts + grouped processes (T13) ----
    private IReadOnlyList<ReceiptRow> _receipts = Array.Empty<ReceiptRow>();
    public IReadOnlyList<ReceiptRow> Receipts { get => _receipts; private set { if (Set(ref _receipts, value)) Raise(nameof(HasReceipts)); } }
    public bool HasReceipts => Receipts.Count > 0;

    private IReadOnlyList<AppRow> _appRows = Array.Empty<AppRow>();
    public IReadOnlyList<AppRow> AppRows { get => _appRows; private set => Set(ref _appRows, value); }

    private bool _groupByApp;
    public bool GroupByApp
    {
        get => _groupByApp;
        set { if (Set(ref _groupByApp, value)) { Raise(nameof(ShowProcessRows)); UpdateProcesses(_lastSnapshot); } }
    }
    public bool ShowProcessRows => !GroupByApp;

    // ---- experiment mode (T19) ----
    private enum ExperimentStep { None, Baseline, Change, After, Complete }
    private ExperimentStep _step = ExperimentStep.None;
    private ExperimentSession? _experiment;
    private DateTimeOffset _stepStarted;

    private string _experimentButton = "Start baseline";
    public string ExperimentButton { get => _experimentButton; private set => Set(ref _experimentButton, value); }

    private string _experimentInstructions = "Measure before and after one change you make yourself, then compare the readings.";
    public string ExperimentInstructions { get => _experimentInstructions; private set => Set(ref _experimentInstructions, value); }

    private string _experimentElapsed = "";
    public string ExperimentElapsed { get => _experimentElapsed; private set => Set(ref _experimentElapsed, value); }

    private IReadOnlyList<ExperimentRow> _experimentRows = Array.Empty<ExperimentRow>();
    public IReadOnlyList<ExperimentRow> ExperimentRows { get => _experimentRows; private set { if (Set(ref _experimentRows, value)) Raise(nameof(HasExperimentReport)); } }
    public bool HasExperimentReport => ExperimentRows.Count > 0;

    private string _experimentSummary = "";
    public string ExperimentSummary { get => _experimentSummary; private set => Set(ref _experimentSummary, value); }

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
        UpdateVerdict(snap);
        UpdateSpikes(snap);
        UpdateReceipts(snap);
        UpdateExperimentElapsed(snap.Now);
        UpdateBaseline(snap);
        CanExport = true;
        Refreshed?.Invoke();
    }

    private static string StateLabel(BottleneckState state) => state switch
    {
        BottleneckState.Idle => "No constraint",
        BottleneckState.CpuBound => "Processor-bound",
        BottleneckState.MemoryPressured => "Memory pressure",
        BottleneckState.DiskBound => "Disk-bound",
        BottleneckState.Mixed => "Mixed pressure",
        _ => "Gathering",
    };

    private void UpdateVerdict(MonitorSnapshot snap)
    {
        var v = snap.Verdict;
        VerdictState = v?.State;
        if (v is null || v.State == BottleneckState.InsufficientEvidence)
        {
            VerdictHeadline = v is not null && !string.IsNullOrWhiteSpace(v.Headline) && v.State == BottleneckState.InsufficientEvidence
                ? v.Headline
                : "Still gathering readings…";
            VerdictLabel = "Gathering";
            VerdictSince = "";
            VerdictEvidence = v?.Evidence ?? Array.Empty<string>();
            VerdictIsNotice = false;
        }
        else
        {
            VerdictHeadline = v.Headline;
            VerdictLabel = StateLabel(v.State);
            VerdictSince = $"since {v.Since.LocalDateTime:HH:mm}";
            VerdictEvidence = v.Evidence;
            VerdictIsNotice = v.State != BottleneckState.Idle;
        }
        SummaryText = snap.Summary ?? "";
    }

    /// <summary>Tray tooltip text: the verdict headline, cut to the NotifyIcon limit of 63 characters.</summary>
    public string TrayText
    {
        get
        {
            var text = VerdictState is null or BottleneckState.InsufficientEvidence
                ? "Local Pulse · still gathering readings"
                : $"Local Pulse · {VerdictHeadline}";
            return text.Length <= 63 ? text : text[..62] + "…";
        }
    }

    private double ChartEnd(MonitorSnapshot snap)
        => (snap.History.Count > 0 ? snap.History[^1].Time : snap.Now).ToUnixTimeMilliseconds();

    private static double ChartX(double end, DateTimeOffset t)
        => 600 * (1 - (end - t.ToUnixTimeMilliseconds()) / 360000.0);

    private void UpdateSpikes(MonitorSnapshot snap)
    {
        double end = ChartEnd(snap);
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            foreach (var spike in snap.Spikes)
            {
                double x = ChartX(end, spike.Time);
                if (x < 0 || x > 600) continue;
                ctx.BeginFigure(new System.Windows.Point(x, 1), false, false);
                ctx.LineTo(new System.Windows.Point(x, 13), true, false);
            }
        }
        geometry.Freeze();
        SpikeGeometry = geometry;

        SpikeLines = snap.Spikes
            .OrderByDescending(s => s.Time)
            .Take(3)
            .Select(s =>
            {
                var who = string.Join(", ", s.Top.Take(3).Select(c => $"{c.App} {c.CpuPercent:0}%"));
                var line = $"{s.Time.LocalDateTime:HH:mm} · {s.Cpu:0}%";
                return string.IsNullOrEmpty(who) ? line : $"{line} · {who}";
            })
            .ToList();
    }

    private static string MiB(double? bytes) => bytes is { } b ? $"{b / 1048576.0:0} MiB" : "—";

    private void UpdateReceipts(MonitorSnapshot snap)
    {
        Receipts = snap.Receipts
            .OrderByDescending(r => r.CpuSeconds)
            .Take(8)
            .Select(r => new ReceiptRow(
                r.DisplayName,
                $"{r.CpuSeconds / 60.0:0.00}",
                MiB(r.PeakPrivateBytes),
                $"{r.AverageCpuPercent:0.0}%"))
            .ToList();
    }

    // ---- experiment mode ----

    /// <summary>Advance the before/after test one step. Nothing on the PC is changed by this.</summary>
    public void AdvanceExperiment()
    {
        var now = DateTimeOffset.Now;
        try
        {
            switch (_step)
            {
                case ExperimentStep.None:
                case ExperimentStep.Complete:
                    _experiment = _monitor.StartExperiment();
                    ExperimentRows = Array.Empty<ExperimentRow>();
                    ExperimentSummary = "";
                    _step = ExperimentStep.Baseline;
                    _stepStarted = now;
                    ExperimentButton = "I've made my change";
                    ExperimentInstructions = "Baseline running. Keep working normally for 2 minutes. Then make one change yourself (for example, close an app) and press \"I've made my change\".";
                    break;
                case ExperimentStep.Baseline:
                    lock (_experiment!) _experiment.MarkChange(now);
                    _step = ExperimentStep.Change;
                    _stepStarted = now;
                    ExperimentButton = "Start after-measurement";
                    ExperimentInstructions = "Change noted. When you are ready to keep working the same way as before, start the after-measurement.";
                    break;
                case ExperimentStep.Change:
                    lock (_experiment!) _experiment.StartAfter(now);
                    _step = ExperimentStep.After;
                    _stepStarted = now;
                    ExperimentButton = "Finish";
                    ExperimentInstructions = "After-measurement running. Keep working the same way for about 2 minutes, then press Finish.";
                    break;
                case ExperimentStep.After:
                    ExperimentReport report;
                    lock (_experiment!) report = _experiment.Finish(now);
                    _monitor.StopExperiment();
                    ShowReport(report);
                    _step = ExperimentStep.Complete;
                    ExperimentButton = "Start a new test";
                    ExperimentInstructions = "Test finished. A difference between the two windows does not prove your change caused it; other activity may also have changed.";
                    ExperimentElapsed = "";
                    break;
            }
        }
        catch (Exception ex)
        {
            _step = ExperimentStep.None;
            _experiment = null;
            _monitor.StopExperiment();
            ExperimentButton = "Start baseline";
            ExperimentElapsed = "";
            ExperimentInstructions = $"The test could not continue: {ex.Message}";
        }
    }

    private void UpdateExperimentElapsed(DateTimeOffset now)
    {
        if (_step is ExperimentStep.Baseline or ExperimentStep.After)
        {
            var e = now - _stepStarted;
            if (e < TimeSpan.Zero) e = TimeSpan.Zero;
            var phase = _step == ExperimentStep.Baseline ? "Baseline" : "After";
            ExperimentElapsed = $"{phase} · {(int)e.TotalMinutes}:{e.Seconds:00} elapsed";
        }
        else if (_step == ExperimentStep.Change)
        {
            ExperimentElapsed = "Waiting for your change";
        }
    }

    private static string OutcomeLabel(ExperimentOutcome o) => o switch
    {
        ExperimentOutcome.DetectableChange => "Detectable change",
        ExperimentOutcome.NoDetectableChange => "No detectable change",
        _ => "Too noisy to tell",
    };

    private void ShowReport(ExperimentReport report)
    {
        ExperimentRows = report.Comparisons.Select(c => new ExperimentRow(
            c.Metric,
            $"{c.BaselineMean:0.0} {c.Unit}",
            $"{c.AfterMean:0.0} {c.Unit}",
            $"{c.MeanDifference:+0.0;-0.0;0.0} {c.Unit} (95% CI {c.CiLower:0.0} to {c.CiUpper:0.0})",
            OutcomeLabel(c.Outcome))).ToList();
        ExperimentSummary = $"{report.BaselineSamples} baseline and {report.AfterSamples} after readings. {report.Summary}";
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

        // CPU and memory come from the fast history; GPU comes from the slow-cadence
        // GPU history. Missing readings break the line (a gap), never a zero.
        IEnumerable<(DateTimeOffset Time, double? Value)> points = SelectedMetric == "gpu"
            ? snap.GpuHistory.Select(p => (p.Time, p.Gpu))
            : snap.History.Select(s =>
            {
                var m = SelectMetric(s, snap);
                return (s.Time, m.IsUsable ? m.Value : (double?)null);
            });

        var geometry = new StreamGeometry();
        var values = new List<double>();
        double end = ChartEnd(snap);
        double? latest = null;

        using (var ctx = geometry.Open())
        {
            bool started = false;
            foreach (var (time, value) in points)
            {
                latest = value;
                if (value is not { } v) { started = false; continue; }
                double x = ChartX(end, time);
                if (x < 0) { started = false; continue; }
                values.Add(v);
                double y = 179 - Math.Clamp(v, 0, 100) * 1.78;
                var pt = new System.Windows.Point(Math.Min(x, 600), y);
                if (!started) { ctx.BeginFigure(pt, false, false); started = true; }
                else ctx.LineTo(pt, true, false);
            }
        }
        geometry.Freeze();

        ChartGeometry = geometry;
        if (values.Count == 0)
        {
            ChartCaption = "No readings available for this resource";
        }
        else
        {
            string current = latest is { } l ? $"Current {l:0}%" : "Current reading unavailable";
            string cadence = SelectedMetric == "gpu" ? " · sampled every 10 seconds" : "";
            ChartCaption = $"{current} · peak {values.Max():0}%{cadence}";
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

        var apps = fresh ? snap!.Apps : Array.Empty<AppGroup>();
        IEnumerable<AppGroup> orderedApps = SortKey == "cpu"
            ? apps.OrderByDescending(a => a.CpuPercent ?? -1)
            : apps.OrderByDescending(a => a.WorkingSetBytes ?? -1);
        AppRows = orderedApps.Take(ExpandedProcesses ? 40 : 8)
            .Select(a => new AppRow(
                a.DisplayName,
                a.Members.Count,
                MiB(a.WorkingSetBytes),
                MiB(a.PrivateBytes),
                a.CpuPercent is { } c ? $"{c:0.0}%" : "—"))
            .ToList();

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
