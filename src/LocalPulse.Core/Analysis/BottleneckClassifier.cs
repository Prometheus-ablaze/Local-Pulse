using System.Globalization;
using LocalPulse.Core.Telemetry;

namespace LocalPulse.Core.Analysis;

/// <summary>
/// Heuristic bottleneck classifier (T8). Looks at the last 60 s of system samples
/// and names the resource that appears to be the binding constraint, with the
/// evidence that produced the verdict. See docs/bottleneck-classifier.md.
///
/// The thresholds are heuristics, not a diagnosis. Missing readings are never
/// treated as zero: a signal whose inputs are unavailable simply cannot fire.
///
/// The classifier is stateful to provide hysteresis: once a resource is flagged it
/// stays flagged until its primary signal stays 10 points below the entry threshold
/// for the whole window. Use one instance per live history stream.
/// </summary>
public sealed class BottleneckClassifier
{
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan MinSpan = TimeSpan.FromSeconds(30);
    public const int MinSamples = 10;

    // Entry thresholds (heuristics).
    public const double CpuEntry = 85;
    public const double CpuEntryNoQueue = 90;
    public const double QueuePerCpuEntry = 1;
    public const double MemoryPercentEntry = 90;
    public const double CommitRatioEntry = 0.9;
    public const double HardFaultsEntry = 100;
    public const double DiskTimeEntry = 80;
    public const double DiskQueueEntry = 2;
    public const double IdleCpu = 20;

    // Release thresholds: 10 points below entry on the primary signal.
    public const double CpuRelease = 75;
    public const double MemoryRelease = 80;      // percent; commit ratio uses 0.8
    public const double DiskTimeRelease = 70;

    private readonly int _processorCount;
    private bool _cpuActive, _memActive, _diskActive;
    private BottleneckState? _lastState;
    private string? _lastHeadline;
    private DateTimeOffset _since;

    public BottleneckClassifier() : this(Environment.ProcessorCount) { }

    /// <summary>Test/replay hook: pin the logical processor count used for the queue rule.</summary>
    public BottleneckClassifier(int processorCount) => _processorCount = Math.Max(1, processorCount);

    public BottleneckVerdict Classify(IReadOnlyList<SystemSample> history, DateTimeOffset now)
    {
        var window = history.Where(s => s.Time > now - Window && s.Time <= now).OrderBy(s => s.Time).ToList();
        var usable = window.Where(s => s.Cpu.IsUsable).ToList();

        if (usable.Count < MinSamples || usable[^1].Time - usable[0].Time < MinSpan)
        {
            // We cannot vouch for any state; drop hysteresis rather than carry a stale verdict.
            _cpuActive = _memActive = _diskActive = false;
            _lastState = BottleneckState.InsufficientEvidence;
            _lastHeadline = null;
            _since = now;
            return new BottleneckVerdict(
                BottleneckState.InsufficientEvidence,
                "Not enough readings yet",
                new[] { $"{usable.Count} usable CPU readings in the last 60 s; need at least {MinSamples} spanning 30 s." },
                now);
        }

        var evidence = new List<string>();

        // ---- CPU ----
        double cpuMean = Mean(usable, s => s.Cpu)!.Value;
        double? queueMean = Mean(usable, s => s.ProcessorQueueLength);
        bool cpuEnter;
        if (queueMean is { } q)
        {
            double perCpu = q / _processorCount;
            cpuEnter = cpuMean >= CpuEntry && perCpu >= QueuePerCpuEntry;
            evidence.Add($"CPU averaged {F(cpuMean)}% over the last 60 s with {F(q)} threads waiting ({F(perCpu, 2)} per logical processor, {_processorCount} processors).");
        }
        else
        {
            cpuEnter = cpuMean >= CpuEntryNoQueue;
            evidence.Add($"CPU averaged {F(cpuMean)}% over the last 60 s. Processor queue length is unavailable, so CPU-bound needs CPU at or above {F(CpuEntryNoQueue)}% on its own.");
        }
        bool cpuHold = _cpuActive && usable.Any(s => s.Cpu.Value >= CpuRelease);
        _cpuActive = cpuEnter || cpuHold;

        // ---- Memory ----
        double? commitRatio = MeanRatio(usable, s => s.CommittedBytes, s => s.CommitLimit);
        double? memPct = Mean(usable, s => s.MemoryPercent);
        double? faults = Mean(usable, s => s.HardFaultsPerSec);
        bool memHigh = (commitRatio >= CommitRatioEntry) || (memPct >= MemoryPercentEntry);
        bool memEnter = false;
        var memParts = new List<string>();
        if (memPct is { } mp) memParts.Add($"RAM in use averaged {F(mp)}%");
        if (commitRatio is { } cr) memParts.Add($"committed memory averaged {F(cr * 100)}% of the commit limit");
        if (memParts.Count > 0) evidence.Add(Capitalize(string.Join("; ", memParts)) + ".");
        if (faults is { } hf)
        {
            memEnter = memHigh && hf >= HardFaultsEntry;
            evidence.Add($"Hard page faults averaged {F(hf)}/s (pressure needs at least {F(HardFaultsEntry)}/s alongside high memory use; not every hard fault is a pagefile read).");
        }
        else if (memHigh)
        {
            evidence.Add("Hard page fault readings are unavailable, so high RAM use alone is not treated as memory pressure.");
        }
        bool memHold = _memActive && faults is not null && usable.Any(s =>
            (s.MemoryPercent.IsUsable && s.MemoryPercent.Value >= MemoryRelease) ||
            (s.CommittedBytes.IsUsable && s.CommitLimit.IsUsable && s.CommitLimit.Value > 0 &&
             s.CommittedBytes.Value / s.CommitLimit.Value >= MemoryRelease / 100));
        _memActive = memEnter || memHold;

        // ---- Disk ----
        double? diskTime = Mean(usable, s => s.DiskTimePercent);
        double? diskQueue = Mean(usable, s => s.DiskQueueLength);
        double? transfers = Mean(usable, s => s.DiskTransfersPerSec);
        bool diskEnter = diskTime >= DiskTimeEntry && diskQueue >= DiskQueueEntry;
        if (diskTime is { } dt && diskQueue is { } dq)
        {
            evidence.Add($"Disk busy time averaged {F(dt)}% with an average queue of {F(dq, 1)} requests.");
            if (transfers is { } tr && tr > 0)
                evidence.Add($"Estimated disk wait ≈ {F(dq / tr * 1000, 1)} ms per request (Little's Law: queue {F(dq, 1)} ÷ {F(tr)} transfers/s).");
        }
        else
        {
            evidence.Add("Disk busy time or queue length is unavailable, so disk-bound cannot be assessed.");
        }
        bool diskHold = _diskActive && usable.Any(s => s.DiskTimePercent.IsUsable && s.DiskTimePercent.Value >= DiskTimeRelease);
        _diskActive = diskEnter || diskHold;

        if (cpuHold && !cpuEnter) evidence.Add($"CPU is still flagged: it has not stayed below {F(CpuRelease)}% for the whole window.");
        if (memHold && !memEnter) evidence.Add($"Memory is still flagged: use has not stayed below {F(MemoryRelease)}% for the whole window.");
        if (diskHold && !diskEnter) evidence.Add($"Disk is still flagged: busy time has not stayed below {F(DiskTimeRelease)}% for the whole window.");

        // ---- Verdict ----
        var active = new List<(BottleneckState s, string name)>();
        if (_cpuActive) active.Add((BottleneckState.CpuBound, "CPU"));
        if (_memActive) active.Add((BottleneckState.MemoryPressured, "memory"));
        if (_diskActive) active.Add((BottleneckState.DiskBound, "disk"));

        BottleneckState state;
        string headline;
        if (active.Count >= 2)
        {
            state = BottleneckState.Mixed;
            headline = $"Several resources are tight at once: {JoinAnd(active.Select(a => a.name))}";
        }
        else if (active.Count == 1)
        {
            state = active[0].s;
            headline = state switch
            {
                BottleneckState.CpuBound => "CPU is the tightest resource",
                BottleneckState.MemoryPressured => "Memory is under pressure",
                _ => "Disk is the tightest resource",
            };
        }
        else
        {
            state = BottleneckState.Idle;
            headline = cpuMean < IdleCpu ? "System is mostly idle" : "No sustained bottleneck";
        }

        if (_lastState != state || (state == BottleneckState.Mixed && _lastHeadline != headline))
            _since = now;
        _lastState = state;
        _lastHeadline = headline;

        evidence.Add("Thresholds are heuristics, not a diagnosis.");
        return new BottleneckVerdict(state, headline, evidence, _since);
    }

    private static double? Mean(List<SystemSample> samples, Func<SystemSample, Metric> pick)
    {
        double sum = 0; int n = 0;
        foreach (var s in samples)
        {
            var m = pick(s);
            if (m.IsUsable) { sum += m.Value!.Value; n++; }
        }
        return n == 0 ? null : sum / n;
    }

    private static double? MeanRatio(List<SystemSample> samples, Func<SystemSample, Metric> num, Func<SystemSample, Metric> den)
    {
        double sum = 0; int n = 0;
        foreach (var s in samples)
        {
            var a = num(s); var b = den(s);
            if (a.IsUsable && b.IsUsable && b.Value > 0) { sum += a.Value!.Value / b.Value!.Value; n++; }
        }
        return n == 0 ? null : sum / n;
    }

    private static string F(double v, int digits = 0) => v.ToString("F" + digits, CultureInfo.InvariantCulture);

    private static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    private static string JoinAnd(IEnumerable<string> items)
    {
        var l = items.ToList();
        return l.Count <= 1 ? string.Join("", l) : string.Join(", ", l.Take(l.Count - 1)) + " and " + l[^1];
    }
}
