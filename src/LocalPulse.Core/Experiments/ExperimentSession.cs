using System.Globalization;
using System.Text;
using LocalPulse.Core.Telemetry;

namespace LocalPulse.Core.Experiments;

/// <summary>
/// A before/after experiment: record a baseline, let the user make one manual
/// change (samples during the change are ignored), record an "after" window,
/// then compare. Results are worded conservatively and never claim a speed-up.
/// Missing readings are excluded, never turned into zero.
/// </summary>
public sealed class ExperimentSession
{
    public const int MinSamplesPerPhase = 10;
    public const int BootstrapIterations = 2000;
    public const int BootstrapSeed = 0;
    public const double Alpha = 0.05;
    public const double MinAbsCliffsDelta = 0.33;

    private const double BytesPerMiB = 1024.0 * 1024.0;

    private sealed record MetricDef(string Name, string Unit, bool IsPercent, Func<SystemSample, Metric> Select, double Scale);

    private static readonly MetricDef[] Metrics =
    {
        new("Available memory", "MiB", false, s => s.FreeMemory, 1.0 / BytesPerMiB),
        new("CPU", "%", true, s => s.Cpu, 1.0),
        new("Memory used", "%", true, s => s.MemoryPercent, 1.0),
    };

    private readonly Dictionary<string, List<double>> _baseline = Metrics.ToDictionary(m => m.Name, _ => new List<double>());
    private readonly Dictionary<string, List<double>> _after = Metrics.ToDictionary(m => m.Name, _ => new List<double>());
    private int _baselineSampleCount;
    private int _afterSampleCount;
    private DateTimeOffset _baselineStart;
    private ExperimentPhase _phase = ExperimentPhase.NotStarted;

    public ExperimentPhase Phase => _phase;

    public DateTimeOffset? ChangeMarkedAt { get; private set; }
    public DateTimeOffset? AfterStartedAt { get; private set; }
    public int BaselineSampleCount => _baselineSampleCount;
    public int AfterSampleCount => _afterSampleCount;

    public void StartBaseline(DateTimeOffset now)
    {
        Require(ExperimentPhase.NotStarted, nameof(StartBaseline));
        _baselineStart = now;
        _phase = ExperimentPhase.Baseline;
    }

    public void MarkChange(DateTimeOffset now)
    {
        Require(ExperimentPhase.Baseline, nameof(MarkChange));
        ChangeMarkedAt = now;
        _phase = ExperimentPhase.Change;
    }

    public void StartAfter(DateTimeOffset now)
    {
        Require(ExperimentPhase.Change, nameof(StartAfter));
        AfterStartedAt = now;
        _phase = ExperimentPhase.After;
    }

    /// <summary>Record a sample into the current phase. Ignored outside Baseline/After.</summary>
    public void Add(SystemSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        Dictionary<string, List<double>> target;
        if (_phase == ExperimentPhase.Baseline) { target = _baseline; _baselineSampleCount++; }
        else if (_phase == ExperimentPhase.After) { target = _after; _afterSampleCount++; }
        else return;

        foreach (var def in Metrics)
        {
            var metric = def.Select(sample);
            if (metric.IsUsable) target[def.Name].Add(metric.Value!.Value * def.Scale);
        }
    }

    public ExperimentReport Finish(DateTimeOffset now)
    {
        Require(ExperimentPhase.After, nameof(Finish));
        _phase = ExperimentPhase.Complete;

        var comparisons = Metrics.Select(Compare).ToList();
        return new ExperimentReport(_baselineStart, now, _baselineSampleCount, _afterSampleCount, comparisons, BuildSummary(comparisons));
    }

    private MetricComparison Compare(MetricDef def)
    {
        var b = _baseline[def.Name];
        var a = _after[def.Name];
        double meanB = Statistics.Mean(b);
        double meanA = Statistics.Mean(a);
        var (lo, hi) = Statistics.BootstrapMeanDiffCi(b, a, BootstrapIterations, 0.95, BootstrapSeed);
        var mw = Statistics.MannWhitneyU(a, b);
        double delta = Statistics.CliffsDelta(a, b); // positive = after tends to be higher
        var outcome = Classify(def, b.Count, a.Count, meanB, lo, hi, mw.PValue, delta);
        return new MetricComparison(def.Name, def.Unit, meanB, meanA, meanA - meanB, lo, hi, mw.PValue, delta, outcome);
    }

    private static ExperimentOutcome Classify(MetricDef def, int nB, int nA, double meanB, double lo, double hi, double p, double delta)
    {
        if (nB < MinSamplesPerPhase || nA < MinSamplesPerPhase || double.IsNaN(lo) || double.IsNaN(hi))
            return ExperimentOutcome.TooNoisyToTell;

        bool ciExcludesZero = lo > 0 || hi < 0;
        if (p < Alpha && ciExcludesZero && Math.Abs(delta) >= MinAbsCliffsDelta)
            return ExperimentOutcome.DetectableChange;

        double maxWidth = def.IsPercent ? 5.0 : 0.2 * Math.Abs(meanB);
        if (hi - lo > maxWidth) return ExperimentOutcome.TooNoisyToTell;

        return ExperimentOutcome.NoDetectableChange;
    }

    private string BuildSummary(IReadOnlyList<MetricComparison> comparisons)
    {
        var sb = new StringBuilder();
        var defs = Metrics.ToDictionary(m => m.Name);
        foreach (var c in comparisons)
        {
            var def = defs[c.Metric];
            switch (c.Outcome)
            {
                case ExperimentOutcome.DetectableChange:
                    string dir = c.MeanDifference >= 0 ? "higher" : "lower";
                    sb.Append($"{c.Metric} was {dir} after the change ({Signed(c.MeanDifference, def)}, 95% CI {Signed(c.CiLower, def, false)} to {Signed(c.CiUpper, def)}). ");
                    break;
                case ExperimentOutcome.NoDetectableChange:
                    sb.Append($"No detectable change in {c.Metric} (difference {Signed(c.MeanDifference, def)}, 95% CI {Signed(c.CiLower, def, false)} to {Signed(c.CiUpper, def)}). ");
                    break;
                default:
                    int nB = _baseline[c.Metric].Count, nA = _after[c.Metric].Count;
                    sb.Append(nB < MinSamplesPerPhase || nA < MinSamplesPerPhase
                        ? $"{c.Metric}: too few readings to tell ({nB} before, {nA} after; at least {MinSamplesPerPhase} each are needed). "
                        : $"{c.Metric}: too noisy to tell; the readings varied too much to separate the change from normal ups and downs. ");
                    break;
            }
        }

        if (comparisons.Any(c => c.Outcome == ExperimentOutcome.DetectableChange))
            sb.Append("This shows a measured difference, not that your PC got faster. Other activity on the PC during the test can also cause differences.");
        else
            sb.Append("Other activity on the PC during the test can also affect these readings.");
        return sb.ToString().Trim();
    }

    private static string Signed(double value, MetricDef def, bool withUnit = true)
    {
        string num = def.IsPercent
            ? value.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture)
            : value.ToString("+0;-0;0", CultureInfo.InvariantCulture);
        if (!withUnit) return num;
        return def.IsPercent ? num + " percentage points" : num + " " + def.Unit;
    }

    private void Require(ExperimentPhase expected, string action)
    {
        if (_phase != expected)
            throw new InvalidOperationException($"Cannot {action} while the experiment is in the {_phase} phase (expected {expected}).");
    }
}
