using LocalPulse.Core.Analysis;
using LocalPulse.Core.Attribution;
using LocalPulse.Core.Telemetry;
using Xunit;

namespace LocalPulse.Tests;

public class ClassifierTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_000_000);
    private static readonly TimeSpan Iv = TimeSpan.FromSeconds(3);

    private static Metric M(double? v, string unit, DateTimeOffset t)
        => v is { } x ? Metric.Valid(x, unit, "test", t, Iv) : Metric.Unavailable(unit, "test", t, Iv);

    private sealed record S(
        double? Cpu = 10, double? Queue = 0, double? Mem = 40, double? Committed = 4e9, double? Limit = 20e9,
        double? Faults = 0, double? DiskTime = 5, double? DiskQueue = 0.1, double? Transfers = 50);

    /// <summary>20 samples, 3 s apart, ending at <paramref name="end"/> (57 s span).</summary>
    private static List<SystemSample> Build(S s, DateTimeOffset? end = null, int count = 20)
    {
        var e = end ?? Now;
        var list = new List<SystemSample>();
        for (int i = count - 1; i >= 0; i--)
        {
            var t = e - TimeSpan.FromSeconds(3 * i);
            list.Add(new SystemSample
            {
                Time = t,
                Cpu = M(s.Cpu, "percent", t),
                MemoryPercent = M(s.Mem, "percent", t),
                TotalMemory = M(16e9, "bytes", t),
                FreeMemory = M(16e9 * (1 - (s.Mem ?? 0) / 100), "bytes", t),
                CommittedBytes = M(s.Committed, "bytes", t),
                CommitLimit = M(s.Limit, "bytes", t),
                HardFaultsPerSec = M(s.Faults, "faults/s", t),
                ProcessorQueueLength = M(s.Queue, "threads", t),
                DiskTimePercent = M(s.DiskTime, "percent", t),
                DiskQueueLength = M(s.DiskQueue, "requests", t),
                DiskTransfersPerSec = M(s.Transfers, "transfers/s", t),
            });
        }
        return list;
    }

    private static BottleneckClassifier New() => new(processorCount: 4);

    [Fact]
    public void TooFewOrTooShortIsInsufficientEvidence()
    {
        var c = New();
        Assert.Equal(BottleneckState.InsufficientEvidence, c.Classify(Build(new S(Cpu: 99), count: 5), Now).State);
        // 15 samples but only 14 s span.
        var dense = Enumerable.Range(0, 15).Select(i => Build(new S(Cpu: 99), Now - TimeSpan.FromSeconds(i), 1)[0]).ToList();
        Assert.Equal(BottleneckState.InsufficientEvidence, c.Classify(dense, Now).State);
        // Unavailable CPU readings are not usable, never zero.
        var v = c.Classify(Build(new S(Cpu: null)), Now);
        Assert.Equal(BottleneckState.InsufficientEvidence, v.State);
    }

    [Fact]
    public void IdleAndNoBottleneck()
    {
        Assert.Equal("System is mostly idle", New().Classify(Build(new S(Cpu: 10)), Now).Headline);
        var v = New().Classify(Build(new S(Cpu: 50)), Now);
        Assert.Equal(BottleneckState.Idle, v.State);
        Assert.Equal("No sustained bottleneck", v.Headline);
    }

    [Fact]
    public void CpuBoundNeedsQueue()
    {
        var v = New().Classify(Build(new S(Cpu: 92, Queue: 6)), Now);
        Assert.Equal(BottleneckState.CpuBound, v.State);
        Assert.Contains(v.Evidence, e => e.Contains("1.50 per logical processor"));

        // High CPU but short queue -> not CPU-bound.
        Assert.NotEqual(BottleneckState.CpuBound, New().Classify(Build(new S(Cpu: 92, Queue: 1)), Now).State);
    }

    [Fact]
    public void CpuBoundWithoutQueueNeeds90AndSaysSo()
    {
        Assert.Equal(BottleneckState.Idle, New().Classify(Build(new S(Cpu: 87, Queue: null)), Now).State);
        var v = New().Classify(Build(new S(Cpu: 95, Queue: null)), Now);
        Assert.Equal(BottleneckState.CpuBound, v.State);
        Assert.Contains(v.Evidence, e => e.Contains("queue length is unavailable"));
    }

    [Fact]
    public void MemoryPressureNeedsHardFaults()
    {
        var v = New().Classify(Build(new S(Cpu: 30, Mem: 95, Faults: 250)), Now);
        Assert.Equal(BottleneckState.MemoryPressured, v.State);

        // Commit ratio alone can satisfy the "high memory" half.
        Assert.Equal(BottleneckState.MemoryPressured,
            New().Classify(Build(new S(Cpu: 30, Mem: 60, Committed: 19e9, Limit: 20e9, Faults: 250)), Now).State);

        // High RAM but few hard faults -> not pressure.
        Assert.NotEqual(BottleneckState.MemoryPressured, New().Classify(Build(new S(Cpu: 30, Mem: 95, Faults: 10)), Now).State);

        // Hard faults unavailable -> RAM% alone never classifies.
        var u = New().Classify(Build(new S(Cpu: 30, Mem: 99, Faults: null)), Now);
        Assert.NotEqual(BottleneckState.MemoryPressured, u.State);
        Assert.Contains(u.Evidence, e => e.Contains("Hard page fault readings are unavailable"));
    }

    [Fact]
    public void DiskBoundWithLittlesLawEvidence()
    {
        var v = New().Classify(Build(new S(Cpu: 30, DiskTime: 95, DiskQueue: 4, Transfers: 200)), Now);
        Assert.Equal(BottleneckState.DiskBound, v.State);
        Assert.Contains(v.Evidence, e => e.Contains("20.0 ms") && e.Contains("Little's Law"));

        Assert.NotEqual(BottleneckState.DiskBound,
            New().Classify(Build(new S(Cpu: 30, DiskTime: 95, DiskQueue: 1)), Now).State);
        Assert.NotEqual(BottleneckState.DiskBound,
            New().Classify(Build(new S(Cpu: 30, DiskTime: null, DiskQueue: 5)), Now).State);
    }

    [Fact]
    public void TwoSignalsIsMixed()
    {
        var v = New().Classify(Build(new S(Cpu: 95, Queue: 8, DiskTime: 90, DiskQueue: 3)), Now);
        Assert.Equal(BottleneckState.Mixed, v.State);
        Assert.Contains("CPU and disk", v.Headline);
    }

    [Fact]
    public void HysteresisHoldsThenReleases()
    {
        var c = New();
        var t0 = Now;
        var entered = c.Classify(Build(new S(Cpu: 95, Queue: 8), t0), t0);
        Assert.Equal(BottleneckState.CpuBound, entered.State);
        Assert.Equal(t0, entered.Since);

        // CPU drops to 80%: below entry (85) but above release (75) -> still CPU-bound, Since kept.
        var t1 = t0 + TimeSpan.FromSeconds(60);
        var held = c.Classify(Build(new S(Cpu: 80, Queue: 8), t1), t1);
        Assert.Equal(BottleneckState.CpuBound, held.State);
        Assert.Equal(t0, held.Since);
        Assert.Contains(held.Evidence, e => e.Contains("still flagged"));

        // Window mostly below 75 but one sample at 78 -> still held.
        var t2 = t1 + TimeSpan.FromSeconds(60);
        var mostly = Build(new S(Cpu: 60, Queue: 8), t2);
        mostly[5] = mostly[5] with { Cpu = M(78, "percent", mostly[5].Time) };
        Assert.Equal(BottleneckState.CpuBound, c.Classify(mostly, t2).State);

        // Whole window below 75 -> released.
        var t3 = t2 + TimeSpan.FromSeconds(60);
        var released = c.Classify(Build(new S(Cpu: 60, Queue: 8), t3), t3);
        Assert.Equal(BottleneckState.Idle, released.State);
        Assert.Equal(t3, released.Since);

        // A fresh classifier would not have entered at 80%.
        Assert.Equal(BottleneckState.Idle, New().Classify(Build(new S(Cpu: 80, Queue: 8), t1), t1).State);
    }

    private static AppGroup App(string name, double? cpu, double? priv)
        => new(name.ToLowerInvariant(), name, Array.Empty<ProcessSample>(), cpu, null, priv);

    [Fact]
    public void SummarySentences()
    {
        var apps = new[] { App("Chrome", 20, 3e9), App("Teams", 40, 1e9), App("Ghost", null, null) };
        var since = Now - TimeSpan.FromMinutes(20);

        Assert.Equal("Memory is the tightest resource and has been for 20 minutes; Chrome holds the most private memory.",
            SummaryWriter.Write(new BottleneckVerdict(BottleneckState.MemoryPressured, "Memory is under pressure", Array.Empty<string>(), since), apps, Now));

        Assert.Equal("CPU is the tightest resource and has been for 20 minutes; Teams is using the most CPU.",
            SummaryWriter.Write(new BottleneckVerdict(BottleneckState.CpuBound, "CPU is the tightest resource", Array.Empty<string>(), since), apps, Now));

        Assert.Equal("CPU is the tightest resource and has been for under a minute.",
            SummaryWriter.Write(new BottleneckVerdict(BottleneckState.CpuBound, "x", Array.Empty<string>(), Now), Array.Empty<AppGroup>(), Now));

        Assert.Equal("Still gathering readings…",
            SummaryWriter.Write(new BottleneckVerdict(BottleneckState.InsufficientEvidence, "x", Array.Empty<string>(), Now), apps));

        var verdict = New().Classify(Build(new S(Cpu: 30, DiskTime: 95, DiskQueue: 4)), Now);
        var text = SummaryWriter.Write(verdict, apps, Now + TimeSpan.FromMinutes(5));
        Assert.Equal("Disk is the tightest resource and has been for 5 minutes.", text);
        Assert.DoesNotContain("faster", text, StringComparison.OrdinalIgnoreCase);
    }
}
