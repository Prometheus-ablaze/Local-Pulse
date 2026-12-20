using System.Globalization;
using LocalPulse.Core.Telemetry;

namespace LocalPulse.Core.Baseline;

/// <summary>What the machine's own history says about the current hour.</summary>
public sealed record BaselineInsight(
    int HoursRecorded,
    HeatmapModel CpuHeatmap,
    HeatmapModel MemoryHeatmap,
    ControlLimits? CpuLimits,
    ControlLimits? MemoryLimits,
    double? CurrentCpuMean,
    double? CurrentMemoryMean,
    IReadOnlyList<string> Findings,
    string Summary);

/// <summary>
/// Feeds an opt-in <see cref="HourlyStore"/>, saves it periodically, and compares the current
/// hour with the machine's own completed hours using Shewhart limits and Western Electric rules.
/// "Unusual" means unusual for this PC; it is not a diagnosis. Missing hours are skipped, never zero.
/// </summary>
public sealed class BaselineTracker
{
    /// <summary>Completed hours needed before any comparison is made.</summary>
    public const int MinHours = 24;
    /// <summary>Usable samples an hour needs to count (100 x 3 s = 5 minutes).</summary>
    public const int MinSamplesPerHour = 100;
    /// <summary>Completed hours shown before the current one when applying run rules.</summary>
    public const int RecentHours = 24;

    private readonly HourlyStore _store;
    private readonly TimeSpan _saveEvery;
    private readonly TimeSpan _insightEvery;
    private readonly object _gate = new();
    private DateTimeOffset? _lastSave;
    private DateTimeOffset? _insightAt;
    private BaselineInsight? _insight;

    public BaselineTracker(HourlyStore store, TimeSpan? saveEvery = null, TimeSpan? insightEvery = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _saveEvery = saveEvery ?? TimeSpan.FromMinutes(5);
        _insightEvery = insightEvery ?? TimeSpan.FromMinutes(1);
    }

    /// <summary>Last save failure, or null. A failed save never stops collection.</summary>
    public string? LastError { get; private set; }

    public void Add(SystemSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        _store.Add(sample);
        bool due;
        lock (_gate)
        {
            _lastSave ??= sample.Time;
            due = sample.Time - _lastSave.Value >= _saveEvery;
            if (due) _lastSave = sample.Time;
        }
        if (due) Flush();
    }

    /// <summary>Write the store to disk now. Errors are recorded in <see cref="LastError"/>.</summary>
    public void Flush()
    {
        try { _store.Save(); LastError = null; }
        catch (Exception ex) { LastError = $"Could not save hourly history ({ex.Message})"; }
    }

    /// <summary>Cached insight, recomputed at most once per insight interval.</summary>
    public BaselineInsight GetInsight(DateTimeOffset now)
    {
        lock (_gate)
        {
            if (_insight is not null && _insightAt is { } at && now - at < _insightEvery && now >= at)
                return _insight;
        }
        var insight = Analyze(_store.Load(), now);
        lock (_gate) { _insight = insight; _insightAt = now; }
        return insight;
    }

    /// <summary>Pure comparison of the current hour with completed hours. Testable without I/O.</summary>
    public static BaselineInsight Analyze(IReadOnlyList<HourlyAggregate> hours, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(hours);
        var currentHour = HourlyStore.TruncateToHour(now);
        var completed = hours
            .Where(h => h.HourStart < currentHour && h.Samples >= MinSamplesPerHour)
            .OrderBy(h => h.HourStart)
            .ToList();
        var current = hours.FirstOrDefault(h => h.HourStart == currentHour && h.Samples >= MinSamplesPerHour);

        var cpuMap = HeatmapBuilder.Build(completed, "cpu");
        var memMap = HeatmapBuilder.Build(completed, "memory");
        double? curCpu = current is not null && double.IsFinite(current.CpuMean) ? current.CpuMean : null;
        double? curMem = current is not null && double.IsFinite(current.MemoryMean) ? current.MemoryMean : null;

        if (completed.Count < MinHours)
        {
            return new BaselineInsight(completed.Count, cpuMap, memMap, null, null, curCpu, curMem,
                Array.Empty<string>(),
                $"Building this PC's baseline: {completed.Count} of {MinHours} hours recorded. " +
                "Comparisons start after about a day of use.");
        }

        var findings = new List<string>();
        var cpuLimits = Check("CPU", completed.Select(h => h.CpuMean).ToList(), curCpu, findings);
        var memLimits = Check("Memory use", completed.Select(h => h.MemoryMean).ToList(), curMem, findings);

        string summary;
        if (curCpu is null && curMem is null)
            summary = $"Baseline ready ({completed.Count} hours). This hour needs about 5 minutes of readings before it can be compared.";
        else if (findings.Count == 0)
            summary = $"This hour is within this PC's normal range (based on {completed.Count} hours).";
        else
            summary = string.Join(" ", findings) + " Unusual for this PC is not the same as a problem.";

        return new BaselineInsight(completed.Count, cpuMap, memMap, cpuLimits, memLimits, curCpu, curMem, findings, summary);
    }

    private static ControlLimits? Check(string label, List<double> means, double? current, List<string> findings)
    {
        var usable = means.Where(double.IsFinite).ToList();
        if (usable.Count < MinHours) return null;
        var limits = SpcCalculator.Compute(usable);
        if (current is not { } cur) return limits;

        var series = usable.Skip(Math.Max(0, usable.Count - RecentHours)).Append(cur).ToList();
        int last = series.Count - 1;
        bool flagged = SpcCalculator.WesternElectricViolations(series, limits).Contains(last);
        if (!flagged) return limits;

        var ci = CultureInfo.InvariantCulture;
        string typical = string.Format(ci, "typical {0:0}%, normal range {1:0}–{2:0}%, from {3} hours",
            limits.Mean, limits.Lower, limits.Upper, limits.Samples);
        if (cur > limits.Upper)
            findings.Add(string.Format(ci, "{0} this hour (average {1:0}%) is above this PC's normal range ({2}).", label, cur, typical));
        else if (cur < limits.Lower)
            findings.Add(string.Format(ci, "{0} this hour (average {1:0}%) is below this PC's normal range ({2}).", label, cur, typical));
        else
            findings.Add(string.Format(ci, "{0} has stayed {1} this PC's typical level for several hours ({2}).",
                label, cur > limits.Mean ? "above" : "below", typical));
        return limits;
    }
}
