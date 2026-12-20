using LocalPulse.Core.Experiments;
using LocalPulse.Core.Telemetry;
using Xunit;

namespace LocalPulse.Tests;

public class StatisticsTests
{
    [Fact]
    public void MannWhitney_IdenticalSamples_PIsOne()
    {
        var a = new double[] { 1, 2, 3, 4, 5 };
        var r = Statistics.MannWhitneyU(a, a);
        Assert.Equal(12.5, r.U, 9);
        Assert.Equal(1.0, r.PValue, 6);
    }

    [Fact]
    public void MannWhitney_TextbookU()
    {
        // Pairwise count: U_a = #(a>b) = 3 + 4 + 2 + 4 + 4 = 17.
        var a = new double[] { 19, 22, 16, 29, 24 };
        var b = new double[] { 20, 11, 17, 12 };
        Assert.Equal(17, Statistics.MannWhitneyU(a, b).U, 9);
        Assert.Equal(3, Statistics.MannWhitneyU(b, a).U, 9);
    }

    [Fact]
    public void MannWhitney_TiesUseMidRanks()
    {
        // Ranks: 1 -> 1, the three 2s -> 3, 3 -> 5. R_a = 7, U_a = 7 - 6 = 1.
        var r = Statistics.MannWhitneyU(new double[] { 1, 2, 2 }, new double[] { 2, 3 });
        Assert.Equal(1, r.U, 9);
        Assert.InRange(r.PValue, 0, 1);
    }

    [Fact]
    public void MannWhitney_FullySeparated_SmallP()
    {
        var a = Enumerable.Range(1, 10).Select(i => (double)i).ToArray();
        var b = Enumerable.Range(11, 10).Select(i => (double)i).ToArray();
        var r = Statistics.MannWhitneyU(a, b);
        Assert.Equal(0, r.U, 9);
        // z = (0 - 50 + 0.5) / sqrt(175) = -3.742 -> p ~ 0.000183
        Assert.Equal(-3.742, r.Z, 3);
        Assert.InRange(r.PValue, 0.00015, 0.00022);
    }

    [Fact]
    public void MannWhitney_EmptyInput_PIsOne()
    {
        Assert.Equal(1.0, Statistics.MannWhitneyU(Array.Empty<double>(), new double[] { 1, 2 }).PValue);
        Assert.Equal(1.0, Statistics.MannWhitneyU(new double[] { 1 }, Array.Empty<double>()).PValue);
    }

    [Fact]
    public void NormalCdf_KnownValues()
    {
        Assert.Equal(0.5, Statistics.NormalCdf(0), 6);
        Assert.Equal(0.975, Statistics.NormalCdf(1.959964), 5);
        Assert.Equal(0.8413447, Statistics.NormalCdf(1), 5);
    }

    [Fact]
    public void CliffsDelta_Cases()
    {
        var low = new double[] { 1, 2, 3 };
        var high = new double[] { 4, 5, 6 };
        Assert.Equal(0, Statistics.CliffsDelta(low, low), 9);
        Assert.Equal(1, Statistics.CliffsDelta(high, low), 9);
        Assert.Equal(-1, Statistics.CliffsDelta(low, high), 9);
        // a={1,3}, b={2}: one greater, one less -> 0
        Assert.Equal(0, Statistics.CliffsDelta(new double[] { 1, 3 }, new double[] { 2 }), 9);
    }

    [Fact]
    public void Bootstrap_ConstantSamples_GivesExactDifference()
    {
        var (lo, hi) = Statistics.BootstrapMeanDiffCi(Enumerable.Repeat(10.0, 15).ToArray(), Enumerable.Repeat(15.0, 15).ToArray());
        Assert.Equal(5, lo, 9);
        Assert.Equal(5, hi, 9);
    }

    [Fact]
    public void Bootstrap_IsDeterministicAndBracketsObservedDifference()
    {
        var rng = new Random(42);
        var b = Enumerable.Range(0, 30).Select(_ => 100 + rng.NextDouble() * 10).ToArray();
        var a = Enumerable.Range(0, 30).Select(_ => 108 + rng.NextDouble() * 10).ToArray();
        var ci1 = Statistics.BootstrapMeanDiffCi(b, a, 2000, 0.95, 7);
        var ci2 = Statistics.BootstrapMeanDiffCi(b, a, 2000, 0.95, 7);
        Assert.Equal(ci1, ci2);
        double observed = a.Average() - b.Average();
        Assert.True(ci1.Lower < observed && observed < ci1.Upper);
        Assert.True(ci1.Lower > 0);
    }

    [Fact]
    public void Bootstrap_EmptyInput_IsNaN()
    {
        var (lo, hi) = Statistics.BootstrapMeanDiffCi(Array.Empty<double>(), new double[] { 1 });
        Assert.True(double.IsNaN(lo) && double.IsNaN(hi));
    }
}

public class ExperimentSessionTests
{
    private static readonly DateTimeOffset T0 = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);
    private const double MiB = 1024.0 * 1024.0;

    private static SystemSample Sample(double? freeMiB, double? cpu, double? memPct, int i = 0)
    {
        var t = T0.AddSeconds(i);
        var iv = TimeSpan.FromSeconds(1);
        Metric M(double? v, string unit) => v is { } x ? Metric.Valid(x, unit, "test", t, iv) : Metric.Unavailable(unit, "test", t, iv);
        return new SystemSample
        {
            Time = t,
            Cpu = M(cpu, "percent"),
            MemoryPercent = M(memPct, "percent"),
            TotalMemory = Metric.Valid(16 * 1024 * MiB, "bytes", "test", t, iv),
            FreeMemory = M(freeMiB is { } f ? f * MiB : null, "bytes"),
        };
    }

    private static ExperimentReport Run(IEnumerable<SystemSample> baseline, IEnumerable<SystemSample> after, IEnumerable<SystemSample>? change = null)
    {
        var s = new ExperimentSession();
        s.StartBaseline(T0);
        foreach (var x in baseline) s.Add(x);
        s.MarkChange(T0.AddMinutes(5));
        foreach (var x in change ?? Array.Empty<SystemSample>()) s.Add(x);
        s.StartAfter(T0.AddMinutes(6));
        foreach (var x in after) s.Add(x);
        return s.Finish(T0.AddMinutes(11));
    }

    private static MetricComparison Get(ExperimentReport r, string name) => r.Comparisons.Single(c => c.Metric == name);

    [Fact]
    public void PhaseTransitions_HappyPath()
    {
        var s = new ExperimentSession();
        Assert.Equal(ExperimentPhase.NotStarted, s.Phase);
        s.StartBaseline(T0);
        Assert.Equal(ExperimentPhase.Baseline, s.Phase);
        s.MarkChange(T0);
        Assert.Equal(ExperimentPhase.Change, s.Phase);
        s.StartAfter(T0);
        Assert.Equal(ExperimentPhase.After, s.Phase);
        s.Finish(T0);
        Assert.Equal(ExperimentPhase.Complete, s.Phase);
    }

    [Fact]
    public void InvalidTransitions_Throw()
    {
        var s = new ExperimentSession();
        Assert.Throws<InvalidOperationException>(() => s.MarkChange(T0));
        Assert.Throws<InvalidOperationException>(() => s.StartAfter(T0));
        Assert.Throws<InvalidOperationException>(() => s.Finish(T0));
        s.StartBaseline(T0);
        Assert.Throws<InvalidOperationException>(() => s.StartBaseline(T0));
        Assert.Throws<InvalidOperationException>(() => s.StartAfter(T0));
        Assert.Throws<InvalidOperationException>(() => s.Finish(T0));
        s.MarkChange(T0);
        Assert.Throws<InvalidOperationException>(() => s.Finish(T0));
        s.StartAfter(T0);
        s.Finish(T0);
        Assert.Throws<InvalidOperationException>(() => s.Finish(T0));
        Assert.Throws<InvalidOperationException>(() => s.StartBaseline(T0));
    }

    [Fact]
    public void ChangePhaseSamples_AreIgnored_AndNotStartedSamplesToo()
    {
        var s = new ExperimentSession();
        s.Add(Sample(99999, 99, 99));
        s.StartBaseline(T0);
        for (int i = 0; i < 12; i++) s.Add(Sample(4000, 20, 50, i));
        s.MarkChange(T0);
        for (int i = 0; i < 50; i++) s.Add(Sample(99999, 99, 99, i));
        s.StartAfter(T0);
        for (int i = 0; i < 12; i++) s.Add(Sample(4000, 20, 50, i));
        var r = s.Finish(T0.AddMinutes(1));

        Assert.Equal(12, r.BaselineSamples);
        Assert.Equal(12, r.AfterSamples);
        var mem = Get(r, "Available memory");
        Assert.Equal(4000, mem.BaselineMean, 6);
        Assert.Equal(4000, mem.AfterMean, 6);
        Assert.Equal("MiB", mem.Unit);
        Assert.Equal(ExperimentOutcome.NoDetectableChange, mem.Outcome);
        Assert.Equal(T0, r.BaselineStart);
        Assert.Equal(T0.AddMinutes(1), r.AfterEnd);
    }

    [Fact]
    public void MissingReadings_AreExcluded_NotZero()
    {
        var baseline = Enumerable.Range(0, 12).Select(i => Sample(i % 3 == 0 ? null : 4000, 20, 50, i)).ToList();
        var after = Enumerable.Range(0, 12).Select(i => Sample(4000, null, 50, i)).ToList();
        var r = Run(baseline, after);
        var mem = Get(r, "Available memory");
        Assert.Equal(4000, mem.BaselineMean, 6); // not dragged toward 0
        var cpu = Get(r, "CPU");
        Assert.True(double.IsNaN(cpu.AfterMean));
        Assert.Equal(ExperimentOutcome.TooNoisyToTell, cpu.Outcome);
        // Only 8 usable baseline memory readings (< 10) -> too few to tell.
        Assert.Equal(ExperimentOutcome.TooNoisyToTell, mem.Outcome);
    }

    [Fact]
    public void Outcomes_Detectable_NoDetectable_TooNoisy()
    {
        var rng = new Random(1);
        var baseline = Enumerable.Range(0, 30).Select(i => Sample(
            4000 + rng.NextDouble() * 100,
            30 + rng.NextDouble() * 2,
            20 + rng.NextDouble() * 60, i)).ToList();
        var after = Enumerable.Range(0, 30).Select(i => Sample(
            4400 + rng.NextDouble() * 100,
            30 + rng.NextDouble() * 2,
            20 + rng.NextDouble() * 60, i)).ToList();
        var r = Run(baseline, after);

        var mem = Get(r, "Available memory");
        Assert.Equal(ExperimentOutcome.DetectableChange, mem.Outcome);
        Assert.InRange(mem.MeanDifference, 350, 450);
        Assert.True(mem.CiLower > 0 && mem.CiUpper > mem.CiLower);
        Assert.True(mem.PValue < 0.05);
        Assert.Equal(1.0, mem.CliffsDelta, 9);

        Assert.Equal(ExperimentOutcome.NoDetectableChange, Get(r, "CPU").Outcome);
        Assert.Equal(ExperimentOutcome.TooNoisyToTell, Get(r, "Memory used").Outcome);

        Assert.Contains("Available memory was higher after the change (+", r.Summary);
        Assert.Contains("95% CI", r.Summary);
        Assert.Contains("No detectable change in CPU", r.Summary);
        Assert.Contains("Memory used: too noisy to tell", r.Summary);
        Assert.Contains("This shows a measured difference, not that your PC got faster.", r.Summary);
    }

    [Fact]
    public void FewerThanTenSamples_IsTooNoisy_EvenWithBigDifference()
    {
        var baseline = Enumerable.Range(0, 9).Select(i => Sample(1000 + i, 10 + i * 0.1, 50, i)).ToList();
        var after = Enumerable.Range(0, 9).Select(i => Sample(8000 + i, 90 + i * 0.1, 50, i)).ToList();
        var r = Run(baseline, after);
        Assert.All(r.Comparisons, c => Assert.Equal(ExperimentOutcome.TooNoisyToTell, c.Outcome));
        Assert.Contains("too few readings", r.Summary);
        Assert.DoesNotContain("faster", r.Summary);
    }

    [Fact]
    public void LowerAfter_IsWordedAsLower()
    {
        var baseline = Enumerable.Range(0, 15).Select(i => Sample(4000, 60 + (i % 3), 50, i)).ToList();
        var after = Enumerable.Range(0, 15).Select(i => Sample(4000, 40 + (i % 3), 50, i)).ToList();
        var r = Run(baseline, after);
        var cpu = Get(r, "CPU");
        Assert.Equal(ExperimentOutcome.DetectableChange, cpu.Outcome);
        Assert.Contains("CPU was lower after the change (-20.0 percentage points", r.Summary);
    }

    [Fact]
    public void Summary_NeverClaimsSpeedUp_OutsideDisclaimer()
    {
        var rng = new Random(3);
        var baseline = Enumerable.Range(0, 20).Select(i => Sample(3000 + rng.NextDouble() * 50, 50 + rng.NextDouble(), 70, i)).ToList();
        var after = Enumerable.Range(0, 20).Select(i => Sample(3600 + rng.NextDouble() * 50, 20 + rng.NextDouble(), 60, i)).ToList();
        var r = Run(baseline, after);
        string stripped = r.Summary.Replace("This shows a measured difference, not that your PC got faster.", "");
        Assert.NotEqual(r.Summary, stripped);
        foreach (var banned in new[] { "faster", "speed", "slower", "improved", "boost" })
            Assert.DoesNotContain(banned, stripped, StringComparison.OrdinalIgnoreCase);
    }
}
