using LocalPulse.Core.Rules;
using LocalPulse.Core.Telemetry;
using Xunit;

namespace LocalPulse.Tests;

/// <summary>
/// Faithful port of the original rules.test.mjs. These pin the exact behavior of
/// the deterministic engine so the C# migration cannot silently drift from it.
/// </summary>
public class RuleEngineTests
{
    // Fixed "now" matching the Node test (100000 ms since epoch).
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeMilliseconds(100_000);

    /// <summary>
    /// Build 12 samples spanning 33 seconds ending near Now, mirroring the Node helper
    /// `samples(memory=90, cpu=20)`. A null value yields a non-usable metric.
    /// </summary>
    private static List<SystemSample> Samples(double? memory = 90, double? cpu = 20)
    {
        var list = new List<SystemSample>();
        for (int i = 0; i < 12; i++)
        {
            var t = DateTimeOffset.FromUnixTimeMilliseconds(100_000 - 33_000 + i * 3_000);
            list.Add(MakeSample(t, memory, cpu));
        }
        return list;
    }

    private static SystemSample MakeSample(DateTimeOffset t, double? memory, double? cpu) => new()
    {
        Time = t,
        Cpu = cpu is { } c
            ? Metric.Valid(c, "percent", "os", t, TimeSpan.FromSeconds(3))
            : Metric.Unavailable("percent", "os", t, TimeSpan.FromSeconds(3)),
        MemoryPercent = memory is { } m
            ? Metric.Valid(m, "percent", "os", t, TimeSpan.FromSeconds(3))
            : Metric.Unavailable("percent", "os", t, TimeSpan.FromSeconds(3)),
        TotalMemory = Metric.Valid(16e9, "bytes", "os", t, TimeSpan.FromSeconds(3)),
        FreeMemory = Metric.Valid(4e9, "bytes", "os", t, TimeSpan.FromSeconds(3)),
    };

    private static DetailSnapshot Details(DateTimeOffset time, params DriveSample[] drives) => new()
    {
        Time = time,
        Drives = drives,
    };

    [Fact]
    public void SpikeOrWarmupDoesNotTriggerSustainedAdvice()
    {
        // Single hot sample -> not sustained.
        var single = new List<SystemSample> { MakeSample(Now, 99, 99) };
        Assert.Empty(RuleEngine.Suggest(single, null, Now));

        // 12 calm samples with only the last one spiking -> mean stays low.
        var s = Samples(memory: 30);
        var last = s[^1];
        s[^1] = last with { MemoryPercent = Metric.Valid(99, "percent", "os", last.Time, TimeSpan.FromSeconds(3)) };
        Assert.Empty(RuleEngine.Suggest(s, null, Now));
    }

    [Fact]
    public void SustainedMemoryAndCpuPressureHaveDistinctAdvice()
    {
        var ids = RuleEngine.Suggest(Samples(90, 95), null, Now).Select(r => r.Id).ToArray();
        Assert.Equal(new[] { "memory", "cpu" }, ids);
    }

    [Fact]
    public void StaleSamplesAndStaleDiskDetailsCannotGenerateAdvice()
    {
        var details = Details(DateTimeOffset.FromUnixTimeMilliseconds(0),
            new DriveSample { Name = "C:", Free = 1, Total = 100 });
        // now advanced by 90s: samples fall outside recency AND details are stale.
        var later = Now + TimeSpan.FromMilliseconds(90_000);
        Assert.Empty(RuleEngine.Suggest(Samples(), details, later));
    }

    [Fact]
    public void LowSpaceReportedEmptyDrivesAndMissingCountersAreSafe()
    {
        var details = Details(Now,
            new DriveSample { Name = "C:", Free = 10, Total = 100 },
            new DriveSample { Name = "D:", Free = 0, Total = 0 });
        Assert.Single(RuleEngine.Suggest(new List<SystemSample>(), details, Now));

        // All-null readings cannot sustain anything.
        Assert.Empty(RuleEngine.Suggest(Samples(null, null), null, Now));
    }
}
