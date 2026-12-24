using LocalPulse.Core.Collection;
using LocalPulse.Core.Rules;
using LocalPulse.Core.Telemetry;
using Xunit;

namespace LocalPulse.Tests;

/// <summary>Foundation workstream: GPU aggregation (T2), WMI in-flight guard (T3), advice stabilizer (T6).</summary>
public class FoundationTests
{
    private static readonly DateTimeOffset T0 = DateTimeOffset.FromUnixTimeMilliseconds(1_000_000);

    // ---------- T2: GpuAggregation ----------

    [Fact]
    public void GpuStripsPidPrefixAndSumsAcrossProcesses()
    {
        var rows = new[]
        {
            ("pid_100_luid_0x1_phys_0_eng_0_engtype_3D", 30.0),
            ("pid_200_luid_0x1_phys_0_eng_0_engtype_3D", 25.0),
            ("pid_100_luid_0x1_phys_0_eng_1_engtype_Copy", 40.0),
        };
        Assert.Equal(55.0, GpuAggregation.BusiestEngine(rows));
        Assert.Equal("luid_0x1_phys_0_eng_0_engtype_3D", GpuAggregation.EngineName("pid_100_luid_0x1_phys_0_eng_0_engtype_3D"));
    }

    [Fact]
    public void GpuEmptyInputIsNullNotZero()
    {
        Assert.Null(GpuAggregation.BusiestEngine(Array.Empty<(string, double)>()));
    }

    [Fact]
    public void GpuClampsToZeroToHundred()
    {
        Assert.Equal(100.0, GpuAggregation.BusiestEngine(new[] { ("pid_1_eng_3D", 70.0), ("pid_2_eng_3D", 60.0) }));
        Assert.Equal(0.0, GpuAggregation.BusiestEngine(new[] { ("eng_3D", -5.0) }));
    }

    // ---------- T3: in-flight guard ----------

    [Fact]
    public void StillRunningQueryIsNotStartedAgain()
    {
        var key = "SELECT X FROM Test_Busy_" + Guid.NewGuid();
        using var gate = new ManualResetEventSlim(false);
        int starts = 0;
        List<int> Work() { Interlocked.Increment(ref starts); gate.Wait(); return new List<int> { 1 }; }

        var first = DetailCollector.RunGuarded(key, null, Work, TimeSpan.FromMilliseconds(50));
        Assert.Null(first); // timed out, still running
        // The pool may not have scheduled the work yet under parallel test load.
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref starts) == 1, TimeSpan.FromSeconds(5)));

        var issues = new List<string>();
        var second = DetailCollector.RunGuarded(key, issues, Work, TimeSpan.FromMilliseconds(50));
        Assert.Null(second);
        Assert.Equal(1, Volatile.Read(ref starts));
        Assert.Contains(issues, i => i.Contains("still busy"));

        // Once the stuck task finishes, the query may run again.
        gate.Set();
        List<int>? third = null;
        Assert.True(SpinWait.SpinUntil(
            () => (third = DetailCollector.RunGuarded(key, null, () => new List<int> { 7 }, TimeSpan.FromSeconds(5))) is not null,
            TimeSpan.FromSeconds(5)));
        Assert.Equal(new List<int> { 7 }, third);
    }

    // ---------- T6: AdviceStabilizer ----------

    private static Recommendation Rec(string id, string evidence = "e") => new()
    {
        Id = id,
        Level = RecommendationLevel.Attention,
        Title = id,
        Evidence = evidence,
        Action = "a",
        Note = "n",
    };

    private static List<SystemSample> History(DateTimeOffset end, double? memory, double? cpu = 10)
    {
        var list = new List<SystemSample>();
        for (int i = 0; i < 22; i++)
        {
            var t = end - TimeSpan.FromSeconds(63 - i * 3);
            list.Add(new SystemSample
            {
                Time = t,
                Cpu = cpu is { } c ? Metric.Valid(c, "percent", "os", t, TimeSpan.FromSeconds(3)) : Metric.Unavailable("percent", "os", t, TimeSpan.FromSeconds(3)),
                MemoryPercent = memory is { } m ? Metric.Valid(m, "percent", "os", t, TimeSpan.FromSeconds(3)) : Metric.Unavailable("percent", "os", t, TimeSpan.FromSeconds(3)),
                TotalMemory = Metric.Valid(16e9, "bytes", "os", t, TimeSpan.FromSeconds(3)),
                FreeMemory = Metric.Valid(4e9, "bytes", "os", t, TimeSpan.FromSeconds(3)),
            });
        }
        return list;
    }

    [Fact]
    public void StabilizerShowsNewAdviceImmediately()
    {
        var s = new AdviceStabilizer();
        var outp = s.Stabilize(new[] { Rec("memory") }, History(T0, 90), T0);
        Assert.Equal(new[] { "memory" }, outp.Select(r => r.Id));
    }

    [Fact]
    public void StabilizerHoldsWhileAboveThresholdEvenAfterCooldown()
    {
        var s = new AdviceStabilizer();
        s.Stabilize(new[] { Rec("memory", "v1") }, History(T0, 90), T0);

        var t1 = T0.AddSeconds(10);
        var held = s.Stabilize(Array.Empty<Recommendation>(), History(t1, 85), t1);
        Assert.Equal("v1", Assert.Single(held).Evidence);

        var t2 = T0.AddSeconds(120);
        Assert.Single(s.Stabilize(Array.Empty<Recommendation>(), History(t2, 85), t2));
    }

    [Fact]
    public void StabilizerReleasesAfterCooldownWhenBelowThreshold()
    {
        var s = new AdviceStabilizer();
        s.Stabilize(new[] { Rec("memory") }, History(T0, 90), T0);

        var t1 = T0.AddSeconds(30);
        Assert.Single(s.Stabilize(Array.Empty<Recommendation>(), History(t1, 50), t1)); // cooldown not over

        var t2 = T0.AddSeconds(61);
        Assert.Empty(s.Stabilize(Array.Empty<Recommendation>(), History(t2, 50), t2));
    }

    [Fact]
    public void StabilizerDoesNotHoldBelowEightyOnceCooledDown()
    {
        var s = new AdviceStabilizer();
        s.Stabilize(new[] { Rec("cpu") }, History(T0, 30, cpu: 95), T0);
        var t1 = T0.AddSeconds(60);
        Assert.Empty(s.Stabilize(Array.Empty<Recommendation>(), History(t1, 30, cpu: 79.9), t1));
    }

    [Fact]
    public void StabilizerReleasesWhenNoUsableSamples()
    {
        var s = new AdviceStabilizer();
        s.Stabilize(new[] { Rec("memory") }, History(T0, 90), T0);
        var t1 = T0.AddSeconds(60);
        Assert.Empty(s.Stabilize(Array.Empty<Recommendation>(), History(t1, null), t1));
    }

    [Fact]
    public void StabilizerDriveAdviceUsesCooldownOnlyAndKeepsOrder()
    {
        var s = new AdviceStabilizer();
        s.Stabilize(new[] { Rec("drive-C:"), Rec("memory") }, History(T0, 90), T0);

        var t1 = T0.AddSeconds(20);
        var outp = s.Stabilize(new[] { Rec("cpu") }, History(t1, 90), t1);
        Assert.Equal(new[] { "cpu", "drive-C:", "memory" }, outp.Select(r => r.Id));

        var t2 = T0.AddSeconds(60);
        outp = s.Stabilize(Array.Empty<Recommendation>(), History(t2, 90, cpu: 10), t2);
        // drive released by cooldown; memory still held (mean 90%); cpu still in its own cooldown.
        Assert.Equal(new[] { "memory", "cpu" }, outp.Select(r => r.Id));
    }
}
