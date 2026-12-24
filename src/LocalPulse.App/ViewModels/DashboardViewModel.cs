using System.Collections.ObjectModel;
using System.Windows.Threading;
using LocalPulse.App.Controls;
using LocalPulse.Core.Analysis;
using LocalPulse.Core.Attribution;
using LocalPulse.Core.Collection;
using LocalPulse.Core.Telemetry;

namespace LocalPulse.App.ViewModels;

/// <summary>
/// Drives the tabbed dashboard. Polls the <see cref="MonitorService"/> on the UI thread
/// every 3 seconds and updates bound objects in place, so column sorts, filters,
/// expanded disclosures and the selected tab survive each refresh.
///
/// Pausing stops display updates only; collection keeps running in the background.
/// </summary>
public sealed partial class DashboardViewModel : ObservableBase, IDisposable
{
    public const int TabOverview = 0, TabProcesses = 1, TabMemory = 2, TabStorage = 3, TabAdvice = 4, TabHistory = 5, TabExperiment = 6, TabSources = 7;
    public static readonly int[] WindowChoices = { 60, 180, 360 };

    /// <summary>Local Pulse's own process: shown in the table, but never ranked as a top consumer.</summary>
    private static readonly int SelfPid = Environment.ProcessId;

    private readonly MonitorService _monitor;
    private readonly DispatcherTimer _timer;

    // ---- shell ----
    private int _selectedTab;
    public int SelectedTab
    {
        get => _selectedTab;
        set { if (Set(ref _selectedTab, Math.Clamp(value, TabOverview, TabSources))) RaiseTabFlags(); }
    }
    public bool IsOverviewTab => SelectedTab == TabOverview;
    public bool IsProcessesTab => SelectedTab == TabProcesses;
    public bool IsMemoryTab => SelectedTab == TabMemory;
    public bool IsStorageTab => SelectedTab == TabStorage;
    public bool IsAdviceTab => SelectedTab == TabAdvice;
    public bool IsHistoryTab => SelectedTab == TabHistory;
    public bool IsExperimentTab => SelectedTab == TabExperiment;
    public bool IsSourcesTab => SelectedTab == TabSources;

    private int _windowSeconds = 360;
    public int WindowSeconds
    {
        get => _windowSeconds;
        set
        {
            int v = WindowChoices.Contains(value) ? value : 360;
            if (Set(ref _windowSeconds, v))
            {
                Raise(nameof(IsWindow1)); Raise(nameof(IsWindow3)); Raise(nameof(IsWindow6));
                Raise(nameof(WindowDescription));
                Render(_lastSnapshot);
            }
        }
    }
    public bool IsWindow1 => WindowSeconds == 60;
    public bool IsWindow3 => WindowSeconds == 180;
    public bool IsWindow6 => WindowSeconds == 360;
    public string WindowDescription => Narrative.DescribeWindow(WindowSeconds);

    private bool _paused;
    public bool Paused
    {
        get => _paused;
        set
        {
            if (!Set(ref _paused, value)) return;
            Raise(nameof(PauseLabel));
            if (!value) Refresh(); else Status = "Display paused. Collection continues in the background.";
        }
    }
    public string PauseLabel => Paused ? "Resume" : "Pause";

    private bool _canExport;
    public bool CanExport { get => _canExport; private set => Set(ref _canExport, value); }

    private string _status = "Connecting to your PC";
    public string Status { get => _status; private set => Set(ref _status, value); }

    private string _updated = "Waiting for the first reading";
    public string Updated { get => _updated; private set => Set(ref _updated, value); }

    private string _warnings = "";
    public string Warnings { get => _warnings; private set => Set(ref _warnings, value); }

    private bool _hasWarnings;
    public bool HasWarnings { get => _hasWarnings; private set => Set(ref _hasWarnings, value); }

    private string _hardware = "Reading hardware names";
    public string Hardware { get => _hardware; private set => Set(ref _hardware, value); }

    // ---- rail badges: each tab carries its own live reading ----
    private string _overviewBadge = "";
    public string OverviewBadge { get => _overviewBadge; private set => Set(ref _overviewBadge, value); }
    private bool _overviewAttention;
    public bool OverviewAttention { get => _overviewAttention; private set => Set(ref _overviewAttention, value); }

    private string _processesBadge = Format.Missing;
    public string ProcessesBadge { get => _processesBadge; private set => Set(ref _processesBadge, value); }

    private string _memoryBadge = Format.Missing;
    public string MemoryBadge { get => _memoryBadge; private set => Set(ref _memoryBadge, value); }
    private bool _memoryAttention;
    public bool MemoryAttention { get => _memoryAttention; private set => Set(ref _memoryAttention, value); }

    private string _storageBadge = Format.Missing;
    public string StorageBadge { get => _storageBadge; private set => Set(ref _storageBadge, value); }
    private bool _storageAttention;
    public bool StorageAttention { get => _storageAttention; private set => Set(ref _storageAttention, value); }

    private string _adviceBadge = "";
    public string AdviceBadge { get => _adviceBadge; private set => Set(ref _adviceBadge, value); }
    private bool _adviceAttention;
    public bool AdviceAttention { get => _adviceAttention; private set => Set(ref _adviceAttention, value); }

    private string _sourcesBadge = "";
    public string SourcesBadge { get => _sourcesBadge; private set => Set(ref _sourcesBadge, value); }
    private bool _sourcesAttention;
    public bool SourcesAttention { get => _sourcesAttention; private set => Set(ref _sourcesAttention, value); }

    // ---- overview ----
    private string _headline = "Waiting for the first reading.";
    public string Headline { get => _headline; private set => Set(ref _headline, value); }

    private string _headlineDetail = "Local Pulse reads CPU and memory every 3 seconds.";
    public string HeadlineDetail { get => _headlineDetail; private set => Set(ref _headlineDetail, value); }

    private IReadOnlyList<string> _evidence = Array.Empty<string>();
    /// <summary>What the bottleneck classifier measured, whatever it concluded.</summary>
    public IReadOnlyList<string> Evidence
    {
        get => _evidence;
        private set { if (!_evidence.SequenceEqual(value)) { _evidence = value; Raise(); Raise(nameof(HasEvidence)); } }
    }
    public bool HasEvidence => Evidence.Count > 0;

    private bool _headlineAttention;
    public bool HeadlineAttention { get => _headlineAttention; private set => Set(ref _headlineAttention, value); }

    public MetricPanel CpuPanel { get; } = new("CPU", "All logical processors");
    public MetricPanel MemoryPanel { get; } = new("Memory", "Physical RAM in use");
    public MetricPanel CommitPanel { get; } = new("Commit charge", "Share of the commit limit");
    public MetricPanel DiskPanel { get; } = new("Disk", "Time the disks were busy");
    public MetricPanel GpuPanel { get; } = new("GPU", "Busiest engine, sampled every 10 s") { ShowTimeAxis = true };
    public MetricPanel FaultsPanel { get; } = new("Hard page faults", "Per second", unit: "/s", threshold: double.NaN, maximum: double.NaN) { ShowTimeAxis = true };

    public ObservableCollection<BarRow> TopCpu { get; } = new();
    public ObservableCollection<BarRow> TopMemory { get; } = new();

    private string _topCpuTitle = "Busiest apps by CPU";
    public string TopCpuTitle { get => _topCpuTitle; private set => Set(ref _topCpuTitle, value); }

    private string _topMemoryTitle = "Largest apps by private memory";
    public string TopMemoryTitle { get => _topMemoryTitle; private set => Set(ref _topMemoryTitle, value); }

    private bool _hasProcessData;
    public bool HasProcessData { get => _hasProcessData; private set => Set(ref _hasProcessData, value); }

    // ---- processes ----
    public ObservableCollection<ProcessRow> Processes { get; } = new();

    private string _filterText = "";
    public string FilterText { get => _filterText; set { if (Set(ref _filterText, value ?? "")) UpdateProcesses(_lastSnapshot); } }

    private bool _groupByApp = true;
    public bool GroupByApp
    {
        get => _groupByApp;
        set
        {
            if (!Set(ref _groupByApp, value)) return;
            Raise(nameof(IdColumnHeader));
            Processes.Clear();
            UpdateProcesses(_lastSnapshot);
        }
    }
    public string IdColumnHeader => GroupByApp ? "Instances" : "PID";

    private string _processesTitle = "Waiting for the process list";
    public string ProcessesTitle { get => _processesTitle; private set => Set(ref _processesTitle, value); }

    private string _processSummary = "";
    public string ProcessSummary { get => _processSummary; private set => Set(ref _processSummary, value); }

    // ---- memory ----
    private string _memoryTitle = "Waiting for memory readings";
    public string MemoryTitle { get => _memoryTitle; private set => Set(ref _memoryTitle, value); }

    private double _physicalFraction;
    public double PhysicalFraction { get => _physicalFraction; private set => Set(ref _physicalFraction, value); }
    private string _physicalUsed = Format.Missing;
    public string PhysicalUsed { get => _physicalUsed; private set => Set(ref _physicalUsed, value); }
    private string _physicalAvailable = Format.Missing;
    public string PhysicalAvailable { get => _physicalAvailable; private set => Set(ref _physicalAvailable, value); }
    private string _physicalTotal = Format.Missing;
    public string PhysicalTotal { get => _physicalTotal; private set => Set(ref _physicalTotal, value); }

    private double _commitFraction;
    public double CommitFraction { get => _commitFraction; private set => Set(ref _commitFraction, value); }
    private string _commitUsed = Format.Missing;
    public string CommitUsed { get => _commitUsed; private set => Set(ref _commitUsed, value); }
    private string _commitLimit = Format.Missing;
    public string CommitLimit { get => _commitLimit; private set => Set(ref _commitLimit, value); }
    private string _commitHeadroom = Format.Missing;
    public string CommitHeadroom { get => _commitHeadroom; private set => Set(ref _commitHeadroom, value); }

    public ObservableCollection<BarRow> TopPrivate { get; } = new();

    // ---- storage ----
    public ObservableCollection<DriveRow> Drives { get; } = new();
    private string _storageTitle = "Waiting for drive readings";
    public string StorageTitle { get => _storageTitle; private set => Set(ref _storageTitle, value); }

    // ---- advice ----
    public ObservableCollection<AdviceRow> Advice { get; } = new();
    private bool _hasAdvice;
    public bool HasAdvice { get => _hasAdvice; private set => Set(ref _hasAdvice, value); }
    private string _adviceTitle = "Getting to know your workload";
    public string AdviceTitle { get => _adviceTitle; private set => Set(ref _adviceTitle, value); }
    private string _noAdviceBody = "Keep using your PC normally. CPU and memory suggestions need at least 30 seconds of readings.";
    public string NoAdviceBody { get => _noAdviceBody; private set => Set(ref _noAdviceBody, value); }

    // ---- data sources ----
    public ObservableCollection<SourceRow> Sources { get; } = new();
    private string _sourcesTitle = "Checking each reading";
    public string SourcesTitle { get => _sourcesTitle; private set => Set(ref _sourcesTitle, value); }
    private string _issues = "";
    public string Issues { get => _issues; private set => Set(ref _issues, value); }
    private bool _hasIssues;
    public bool HasIssues { get => _hasIssues; private set => Set(ref _hasIssues, value); }

    private readonly SourceRow _srcCpu = new("CPU utilization");
    private readonly SourceRow _srcMem = new("Physical memory in use");
    private readonly SourceRow _srcAvail = new("Available memory");
    private readonly SourceRow _srcCommit = new("Commit charge");
    private readonly SourceRow _srcLimit = new("Commit limit");
    private readonly SourceRow _srcFaults = new("Hard page faults");
    private readonly SourceRow _srcQueue = new("Threads waiting for CPU");
    private readonly SourceRow _srcDisk = new("Disk busy time");
    private readonly SourceRow _srcDiskQueue = new("Disk queue length");
    private readonly SourceRow _srcGpu = new("GPU, busiest engine");

    private MonitorSnapshot? _lastSnapshot;
    public MonitorSnapshot? LastSnapshot => _lastSnapshot;

    private Verdict? _verdict;
    public Verdict? LastVerdict => _verdict;

    public DashboardViewModel(MonitorService monitor, int initialTab = TabOverview, int windowSeconds = 360)
    {
        _monitor = monitor;
        _selectedTab = Math.Clamp(initialTab, TabOverview, TabSources);
        _windowSeconds = WindowChoices.Contains(windowSeconds) ? windowSeconds : 360;
        foreach (var s in new[] { _srcCpu, _srcMem, _srcAvail, _srcCommit, _srcLimit, _srcFaults, _srcQueue, _srcDisk, _srcDiskQueue, _srcGpu }) Sources.Add(s);
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _timer.Tick += (_, _) => Refresh();
    }

    /// <summary>Start (or restart) display refreshes.</summary>
    public void Resume()
    {
        if (_timer.IsEnabled) return;
        Refresh();
        _timer.Start();
    }

    /// <summary>Stop display refreshes while nobody can see them. Collection is unaffected.</summary>
    public void Suspend() => _timer.Stop();

    public void Refresh()
    {
        if (Paused) return;
        var snap = _monitor.GetSnapshot();
        _lastSnapshot = snap;
        Render(snap);
        CanExport = true;
    }

    /// <summary>Redraw every tab from a snapshot (also used when the window changes while paused).</summary>
    private void Render(MonitorSnapshot? snap)
    {
        if (snap is null) return;
        UpdateShell(snap);
        UpdateMetrics(snap);
        UpdateTopApps(snap);
        UpdateProcesses(snap);
        UpdateMemory(snap);
        UpdateDrives(snap);
        UpdateAdvice(snap);
        UpdateSources(snap);
        UpdateVerdict(snap);
        UpdateSpikes(snap);
        UpdateReceipts(snap);
        UpdateExperimentElapsed(snap.Now);
        UpdateBaseline(snap);
        UpdateRecording();
    }

    private void RaiseTabFlags()
    {
        Raise(nameof(IsOverviewTab)); Raise(nameof(IsProcessesTab)); Raise(nameof(IsMemoryTab));
        Raise(nameof(IsStorageTab)); Raise(nameof(IsAdviceTab)); Raise(nameof(IsHistoryTab));
        Raise(nameof(IsExperimentTab)); Raise(nameof(IsSourcesTab));
    }

    // ------------------------------------------------------------------ shell

    private void UpdateShell(MonitorSnapshot snap)
    {
        var last = snap.History.Count > 0 ? snap.History[^1] : null;
        if (last is not null) Updated = $"Updated {last.Time.LocalDateTime:T}";

        var gpus = snap.Details?.Hardware.Gpus ?? Array.Empty<string>();
        var parts = new List<string> { snap.CpuModel, $"{snap.LogicalProcessors} logical processors" };
        parts.AddRange(gpus);
        Hardware = string.Join("\n", parts);

        var warns = new List<string>();
        if (!string.IsNullOrEmpty(snap.CollectorError))
            warns.Add("Some Windows readings are limited right now. The Data sources tab has the details.");
        if (snap.Details is not null && !snap.DetailsFresh)
            warns.Add("Process, drive and GPU readings are out of date. They refresh every 10 seconds.");
        Warnings = string.Join("\n", warns);
        HasWarnings = warns.Count > 0;

        Status = snap.DetailsFresh
            ? "Reading every 3 seconds"
            : "Reading CPU and memory. Waiting for process, drive and GPU details.";
    }

    // ------------------------------------------------------------------ overview

    private static double? Usable(Metric m) => m.IsUsable ? m.Value : null;

    private static List<SeriesPoint> Series(MonitorSnapshot snap, Func<SystemSample, double?> pick)
        => snap.History.Select(s => new SeriesPoint(s.Time, pick(s))).ToList();

    private static double? CommitPercent(SystemSample s)
        => s.CommittedBytes.IsUsable && s.CommitLimit.IsUsable && s.CommitLimit.Value > 0
            ? 100.0 * s.CommittedBytes.Value!.Value / s.CommitLimit.Value!.Value
            : null;

    private void UpdateMetrics(MonitorSnapshot snap)
    {
        CpuPanel.Update(Series(snap, s => Usable(s.Cpu)), snap.Now, WindowSeconds);
        MemoryPanel.Update(Series(snap, s => Usable(s.MemoryPercent)), snap.Now, WindowSeconds);
        CommitPanel.Update(Series(snap, CommitPercent), snap.Now, WindowSeconds);
        DiskPanel.Update(Series(snap, s => Usable(s.DiskTimePercent)), snap.Now, WindowSeconds);
        GpuPanel.Update(snap.GpuHistory.Select(p => new SeriesPoint(p.Time, p.Gpu)).ToList(), snap.Now, WindowSeconds);
        FaultsPanel.Update(Series(snap, s => Usable(s.HardFaultsPerSec)), snap.Now, WindowSeconds);

        var last = snap.History.Count > 0 ? snap.History[^1] : null;
        MemoryPanel.Subtitle = last?.FreeMemory.IsUsable == true
            ? $"{Format.Gib(last.FreeMemory.Value!.Value)} available"
            : "Physical RAM in use";

        MemoryBadge = MemoryPanel.Current;
        // Steadier than the latest reading: advice and the classifier both use hysteresis.
        MemoryAttention = snap.Advice.Any(a => a.Id == "memory") || snap.Verdict?.State == BottleneckState.MemoryPressured;
    }

    private void UpdateTopApps(MonitorSnapshot snap)
    {
        var groups = snap.Apps; // without Local Pulse
        HasProcessData = groups.Count > 0;

        var cpu = groups.Where(g => g.CpuPercent is not null).OrderByDescending(g => g.CpuPercent).Take(6).ToList();
        FillBars(TopCpu, cpu.Select(g => (g.Key, g.DisplayName, g.CpuPercent!.Value, $"{g.CpuPercent:0.0}%", Tip(g))).ToList());
        TopCpuTitle = cpu.FirstOrDefault() is { } tc && tc.CpuPercent >= 0.5
            ? $"{tc.DisplayName} is the busiest app at {tc.CpuPercent:0.#}% CPU"
            : groups.Count > 0 ? "No app is using noticeable CPU" : "Busiest apps by CPU";

        var mem = groups.Where(g => g.PrivateBytes is not null).OrderByDescending(g => g.PrivateBytes).Take(6).ToList();
        FillBars(TopMemory, mem.Select(g => (g.Key, g.DisplayName, g.PrivateBytes!.Value, Format.Bytes(g.PrivateBytes), Tip(g))).ToList());
        TopMemoryTitle = mem.FirstOrDefault() is { } tm
            ? $"{tm.DisplayName} holds the most private memory at {Format.Bytes(tm.PrivateBytes)}"
            : "Largest apps by private memory";

        var top10 = groups.Where(g => g.PrivateBytes is not null).OrderByDescending(g => g.PrivateBytes).Take(10).ToList();
        FillBars(TopPrivate, top10.Select(g => (g.Key, g.DisplayName, g.PrivateBytes!.Value, Format.Bytes(g.PrivateBytes), Tip(g))).ToList());
    }

    private static string Tip(AppGroup g)
        => (g.Members[0].ExecutablePath ?? "Path not shared by Windows") + (g.Members.Count > 1 ? $"\n{g.Members.Count} instances added together" : "");

    /// <summary>Update a bar list in place, keyed by app, scaled to its largest value.</summary>
    private static void FillBars(ObservableCollection<BarRow> target, IReadOnlyList<(string Key, string Label, double Value, string Display, string Tip)> items)
    {
        double max = items.Count > 0 ? items.Max(i => i.Value) : 0;
        for (int i = 0; i < items.Count; i++)
        {
            var it = items[i];
            BarRow row;
            if (i < target.Count && target[i].Key == it.Key) row = target[i];
            else
            {
                int existing = -1;
                for (int j = i + 1; j < target.Count; j++) if (target[j].Key == it.Key) { existing = j; break; }
                if (existing >= 0) { target.Move(existing, i); row = target[i]; }
                else { row = new BarRow(it.Key); target.Insert(i, row); }
            }
            row.Label = it.Label;
            row.Value = it.Display;
            row.Fraction = max > 0 ? it.Value / max : 0;
            row.IsLead = i == 0;
            row.Tooltip = it.Tip;
        }
        while (target.Count > items.Count) target.RemoveAt(target.Count - 1);
    }

    private void UpdateVerdict(MonitorSnapshot snap)
    {
        var groups = snap.Apps; // without Local Pulse
        var topCpu = groups.Where(g => g.CpuPercent is not null).OrderByDescending(g => g.CpuPercent).FirstOrDefault();
        var topMem = groups.Where(g => g.PrivateBytes is not null).OrderByDescending(g => g.PrivateBytes).FirstOrDefault();
        double observed = snap.History.Count > 1 ? (snap.History[^1].Time - snap.History[0].Time).TotalSeconds : 0;

        _verdict = Narrative.Summarize(new NarrativeInput
        {
            WindowSeconds = WindowSeconds,
            Cpu = CpuPanel.Stats,
            Memory = MemoryPanel.Stats,
            Advice = snap.Advice,
            Bottleneck = snap.Verdict,
            BottleneckSummary = snap.Summary,
            ObservedSeconds = observed,
            TopCpu = topCpu is null ? null : (topCpu.DisplayName, topCpu.CpuPercent!.Value),
            TopMemory = topMem is null ? null : (topMem.DisplayName, topMem.PrivateBytes!.Value),
        });

        Evidence = snap.Verdict?.Evidence ?? Array.Empty<string>();
        Headline = _verdict.Headline;
        HeadlineDetail = _verdict.Detail;
        HeadlineAttention = _verdict.Tone == VerdictTone.Review;
        OverviewBadge = _verdict.ShortLabel;
        OverviewAttention = _verdict.Tone == VerdictTone.Review;
    }

    // ------------------------------------------------------------------ processes

    private void UpdateProcesses(MonitorSnapshot? snap)
    {
        bool fresh = snap?.DetailsFresh == true && snap.Details is not null;
        var all = fresh ? snap!.Details!.Processes : Array.Empty<ProcessSample>();
        string filter = FilterText.Trim();

        bool Matches(string name, string id)
            => filter.Length == 0
               || name.Contains(filter, StringComparison.OrdinalIgnoreCase)
               || id.Equals(filter, StringComparison.Ordinal);

        var keep = new HashSet<string>();
        var byKey = Processes.ToDictionary(r => r.Key);
        var apps = AppGrouper.GroupForDisplay(all); // includes Local Pulse: it is running

        if (GroupByApp)
        {
            foreach (var g in apps)
            {
                if (!Matches(g.DisplayName, "")) continue;
                string key = "app:" + g.Key;
                keep.Add(key);
                if (!byKey.TryGetValue(key, out var row)) { row = new ProcessRow(key); Processes.Add(row); }
                row.UpdateFrom(g);
                row.IsSelf = g.Members.Any(p => p.Pid == SelfPid);
            }
        }
        else
        {
            foreach (var p in all)
            {
                if (!Matches(p.Name, p.Pid.ToString())) continue;
                keep.Add(p.IdentityKey);
                if (!byKey.TryGetValue(p.IdentityKey, out var row)) { row = new ProcessRow(p.IdentityKey); Processes.Add(row); }
                row.UpdateFrom(p);
                row.IsSelf = p.Pid == SelfPid;
            }
        }

        for (int i = Processes.Count - 1; i >= 0; i--)
            if (!keep.Contains(Processes[i].Key)) Processes.RemoveAt(i);

        // Scale bars and pick leaders from other apps only; Local Pulse is listed but not ranked.
        var ranked = Processes.Where(r => !r.IsSelf).ToList();
        double maxCpu = ranked.Select(r => r.Cpu ?? 0).DefaultIfEmpty(0).Max();
        double maxPrivate = ranked.Select(r => r.Private ?? 0).DefaultIfEmpty(0).Max();
        foreach (var r in Processes) r.SetScale(maxCpu, maxPrivate);

        int processCount = all.Count;
        int appCount = apps.Count;
        ProcessesBadge = fresh ? processCount.ToString() : Format.Missing;

        if (!fresh)
        {
            ProcessesTitle = "Waiting for the process list";
            ProcessSummary = "The process list refreshes every 10 seconds.";
            return;
        }

        var topCpu = ranked.Where(r => r.Cpu is not null).OrderByDescending(r => r.Cpu).FirstOrDefault();
        var topMem = ranked.Where(r => r.Private is not null).OrderByDescending(r => r.Private).FirstOrDefault();
        ProcessesTitle = topCpu is not null && topMem is not null && topCpu.Cpu >= 0.5
            ? (topCpu.Key == topMem.Key
                ? $"{topCpu.Name} leads on both CPU and memory"
                : $"{topCpu.Name} leads on CPU, {topMem.Name} on memory")
            : $"{processCount} processes from {appCount} apps";

        ProcessSummary = filter.Length > 0
            ? $"{Processes.Count} of {(GroupByApp ? appCount : processCount)} {(GroupByApp ? "apps" : "processes")} match \"{filter}\""
            : GroupByApp
                ? $"{appCount} apps, {processCount} processes"
                : $"{processCount} processes you have access to";
    }

    // ------------------------------------------------------------------ memory

    private void UpdateMemory(MonitorSnapshot snap)
    {
        var last = snap.History.Count > 0 ? snap.History[^1] : null;
        if (last is null) return;

        if (last.TotalMemory.IsUsable && last.FreeMemory.IsUsable && last.TotalMemory.Value > 0)
        {
            double total = last.TotalMemory.Value!.Value, free = last.FreeMemory.Value!.Value;
            PhysicalFraction = Math.Clamp((total - free) / total, 0, 1);
            PhysicalUsed = Format.Gib(total - free);
            PhysicalAvailable = Format.Gib(free);
            PhysicalTotal = Format.Gib(total);
        }

        double? commitPct = CommitPercent(last);
        if (commitPct is { } cp)
        {
            double used = last.CommittedBytes.Value!.Value, limit = last.CommitLimit.Value!.Value;
            CommitFraction = Math.Clamp(cp / 100.0, 0, 1);
            CommitUsed = Format.Gib(used);
            CommitLimit = Format.Gib(limit);
            CommitHeadroom = Format.Gib(Math.Max(0, limit - used));
        }
        else
        {
            CommitFraction = 0;
            CommitUsed = CommitLimit = CommitHeadroom = Format.Missing;
        }

        string phys = MemoryPanel.Stats.Current is { } m ? $"{m:0}%" : Format.Missing;
        MemoryTitle = commitPct is { } c
            ? $"Physical memory is {phys} used; commit is at {c:0}% of its limit"
            : $"Physical memory is {phys} used";
    }

    // ------------------------------------------------------------------ storage

    private void UpdateDrives(MonitorSnapshot snap)
    {
        if (!snap.DetailsFresh || snap.Details?.Drives is not { Count: > 0 } drives)
        {
            if (snap.Details is null) { StorageTitle = "Waiting for drive readings"; StorageBadge = Format.Missing; }
            return; // keep the last known drives on screen while details are briefly stale
        }

        var byName = Drives.ToDictionary(d => d.Name);
        var keep = new HashSet<string>();
        foreach (var d in drives.OrderBy(d => d.Total > 0 ? d.Free / d.Total : 1))
        {
            keep.Add(d.Name);
            if (!byName.TryGetValue(d.Name, out var row)) { row = new DriveRow(d.Name); Drives.Add(row); }
            row.Total = d.Total;
            row.Free = d.Free;
        }
        for (int i = Drives.Count - 1; i >= 0; i--)
            if (!keep.Contains(Drives[i].Name)) Drives.RemoveAt(i);

        // Keep the fullest drive first.
        var ordered = Drives.OrderBy(d => d.FreeFraction).ToList();
        for (int i = 0; i < ordered.Count; i++)
        {
            int at = Drives.IndexOf(ordered[i]);
            if (at != i) Drives.Move(at, i);
        }

        var tightest = ordered.FirstOrDefault();
        if (tightest is null) return;
        int low = ordered.Count(d => d.IsLow);
        StorageBadge = tightest.FreePercentDisplay;
        StorageAttention = low > 0;
        StorageTitle = low > 0
            ? $"{tightest.Name} has the least room: {Format.Gib(tightest.Free)} free ({tightest.FreeFraction * 100:0}%)"
            : ordered.Count == 1
                ? $"{tightest.Name} has {Format.Gib(tightest.Free)} free ({tightest.FreeFraction * 100:0}%)"
                : $"Every drive has at least {tightest.FreeFraction * 100:0}% free";
    }

    // ------------------------------------------------------------------ advice

    private void UpdateAdvice(MonitorSnapshot snap)
    {
        double duration = snap.History.Count > 1 ? (snap.History[^1].Time - snap.History[0].Time).TotalSeconds : 0;
        int n = snap.Advice.Count;
        HasAdvice = n > 0;
        AdviceAttention = n > 0;
        AdviceBadge = n > 0 ? n.ToString() : duration < Narrative.MinObservationSeconds ? "Soon" : "None";

        AdviceTitle = n switch
        {
            0 when duration < Narrative.MinObservationSeconds => "Getting to know your workload",
            0 => "No sustained load to act on",
            1 => "One suggestion to review",
            _ => $"{n} suggestions to review",
        };
        NoAdviceBody = duration < Narrative.MinObservationSeconds
            ? "Keep using your PC normally. CPU and memory suggestions need at least 30 seconds of readings."
            : "No CPU, memory or free-space reading crosses the suggestion thresholds right now. This is not a full health check.";

        var byId = Advice.ToDictionary(a => a.Id);
        var keep = new HashSet<string>();
        for (int i = 0; i < snap.Advice.Count; i++)
        {
            var r = snap.Advice[i];
            keep.Add(r.Id);
            if (!byId.TryGetValue(r.Id, out var row))
            {
                row = new AdviceRow(r.Id);
                if (i < Advice.Count) Advice.Insert(i, row); else Advice.Add(row);
            }
            row.UpdateFrom(r);
        }
        for (int i = Advice.Count - 1; i >= 0; i--)
            if (!keep.Contains(Advice[i].Id)) Advice.RemoveAt(i);
    }

    // ------------------------------------------------------------------ data sources

    private void UpdateSources(MonitorSnapshot snap)
    {
        var last = snap.History.Count > 0 ? snap.History[^1] : null;
        if (last is not null)
        {
            _srcCpu.UpdateFrom(last.Cpu, Format.Percent(last.Cpu.Value), snap.Now);
            _srcMem.UpdateFrom(last.MemoryPercent, Format.Percent(last.MemoryPercent.Value), snap.Now);
            _srcAvail.UpdateFrom(last.FreeMemory, Format.Bytes(last.FreeMemory.Value), snap.Now);
            _srcCommit.UpdateFrom(last.CommittedBytes, Format.Bytes(last.CommittedBytes.Value), snap.Now);
            _srcLimit.UpdateFrom(last.CommitLimit, Format.Bytes(last.CommitLimit.Value), snap.Now);
            _srcFaults.UpdateFrom(last.HardFaultsPerSec, last.HardFaultsPerSec.Value is { } f ? $"{f:0}/s" : Format.Missing, snap.Now);
        }
        if (last is not null)
        {
            _srcQueue.UpdateFrom(last.ProcessorQueueLength, last.ProcessorQueueLength.Value is { } q ? $"{q:0}" : Format.Missing, snap.Now);
            _srcDisk.UpdateFrom(last.DiskTimePercent, Format.Percent(last.DiskTimePercent.Value), snap.Now);
            _srcDiskQueue.UpdateFrom(last.DiskQueueLength, last.DiskQueueLength.Value is { } dq ? $"{dq:0.0}" : Format.Missing, snap.Now);
        }
        if (snap.Details is { } d)
            _srcGpu.UpdateFrom(d.Gpu, Format.Percent(d.Gpu.Value), snap.Now, stale: !snap.DetailsFresh);

        int bad = Sources.Count(s => !s.IsOk);
        SourcesBadge = bad == 0 ? "All valid" : $"{bad} limited";
        SourcesAttention = false; // limited readings are expected without elevation; not an alert
        SourcesTitle = bad == 0
            ? $"All {Sources.Count} readings are valid"
            : $"{Sources.Count - bad} of {Sources.Count} readings are valid";

        // The monitor joins collector issues and feature notes with this separator.
        var issues = (snap.CollectorError ?? "").Split(" · ", StringSplitOptions.RemoveEmptyEntries).ToList();
        Issues = string.Join("\n", issues);
        HasIssues = issues.Count > 0;
    }

    public void Dispose() => _timer.Stop();
}
