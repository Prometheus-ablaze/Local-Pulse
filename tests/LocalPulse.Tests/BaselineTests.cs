using LocalPulse.Core.Baseline;
using LocalPulse.Core.Replay;
using LocalPulse.Core.Telemetry;
using Xunit;

namespace LocalPulse.Tests;

public class BaselineTests : IDisposable
{
    // Monday 2026-01-05 10:00 at +02:00.
    private static readonly DateTimeOffset Start = new(2026, 1, 5, 10, 0, 0, TimeSpan.FromHours(2));
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lp-baseline-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    // ---- SyntheticTelemetry ----

    [Fact]
    public void Synthetic_IsDeterministicAndConsistent()
    {
        var a = SyntheticTelemetry.Generate(Start, TimeSpan.FromMinutes(1), 5, i => i * 50, _ => 25, seed: 7);
        var b = SyntheticTelemetry.Generate(Start, TimeSpan.FromMinutes(1), 5, i => i * 50, _ => 25, seed: 7);
        Assert.Equal(a.Select(s => s.Cpu.Value), b.Select(s => s.Cpu.Value));

        var exact = SyntheticTelemetry.Generate(Start, TimeSpan.FromMinutes(1), 5, i => i * 50, _ => 25);
        Assert.Equal(new double?[] { 0, 50, 100, 100, 100 }, exact.Select(s => s.Cpu.Value));
        var s0 = exact[0];
        Assert.Equal("synthetic", s0.Cpu.Source);
        Assert.Equal(Availability.Valid, s0.MemoryPercent.Status);
        Assert.Equal(16d * 1024 * 1024 * 1024, s0.TotalMemory.Value);
        Assert.Equal(0.75 * 16d * 1024 * 1024 * 1024, s0.FreeMemory.Value!.Value, 3);
        Assert.Equal(Start.AddMinutes(4), exact[4].Time);
    }

    [Fact]
    public void Synthetic_WithGap_MarksCpuUnavailable()
    {
        var s = SyntheticTelemetry.WithGap(SyntheticTelemetry.Generate(Start, TimeSpan.FromMinutes(1), 5, _ => 10, _ => 20), 1, 3);
        Assert.Equal(new[] { true, false, false, false, true }, s.Select(x => x.Cpu.IsUsable));
        Assert.All(s, x => Assert.True(x.MemoryPercent.IsUsable));
    }

    // ---- HourlyStore ----

    [Fact]
    public void HourlyStore_BucketsByHourKeepingOffset()
    {
        var store = new HourlyStore(_dir);
        // 150 one-minute samples starting 10:00 -> hours 10, 11 and half of 12.
        foreach (var s in SyntheticTelemetry.Generate(Start, TimeSpan.FromMinutes(1), 150, i => i / 60 * 10 + 5, _ => 40))
            store.Add(s);

        var hours = store.Load();
        Assert.Equal(3, hours.Count);
        Assert.Equal(new[] { 60, 60, 30 }, hours.Select(h => h.Samples));
        Assert.Equal(Start, hours[0].HourStart);
        Assert.Equal(TimeSpan.FromHours(2), hours[1].HourStart.Offset);
        Assert.Equal(11, hours[1].HourStart.Hour);
        Assert.Equal(new[] { 5d, 15d, 25d }, hours.Select(h => h.CpuMean));
        Assert.All(hours, h => Assert.Equal(40, h.MemoryMean));
    }

    [Fact]
    public void HourlyStore_P95IsNearestRank()
    {
        var store = new HourlyStore(_dir);
        // values 1..20 within one hour: nearest rank ceil(0.95*20)=19 -> 19.
        foreach (var s in SyntheticTelemetry.Generate(Start, TimeSpan.FromMinutes(1), 20, i => i + 1, i => 100 - i))
            store.Add(s);
        var h = Assert.Single(store.Load());
        Assert.Equal(19, h.CpuP95);
        Assert.Equal(99, h.MemoryP95); // memory 81..100 -> 19th smallest = 99
        Assert.Equal(10.5, h.CpuMean);
        Assert.Equal(1, HourlyStore.NearestRank(new double[] { 1 }, 95));
        Assert.True(double.IsNaN(HourlyStore.NearestRank(Array.Empty<double>(), 95)));
    }

    [Fact]
    public void HourlyStore_GapsAreExcludedNotZero()
    {
        var store = new HourlyStore(_dir);
        var samples = SyntheticTelemetry.WithGap(SyntheticTelemetry.Generate(Start, TimeSpan.FromMinutes(1), 10, _ => 50, _ => 30), 0, 4);
        foreach (var s in samples) store.Add(s);
        var h = Assert.Single(store.Load());
        Assert.Equal(10, h.Samples);        // memory still usable on every sample
        Assert.Equal(50, h.CpuMean);        // gap not averaged in as zero
        Assert.Equal(50, h.CpuP95);

        // An hour with no usable CPU at all reports NaN, not 0.
        var store2 = new HourlyStore(_dir + "-2");
        foreach (var s in SyntheticTelemetry.WithGap(SyntheticTelemetry.Generate(Start, TimeSpan.FromMinutes(1), 3, _ => 50, _ => 30), 0, 2))
            store2.Add(s);
        var h2 = Assert.Single(store2.Load());
        Assert.True(double.IsNaN(h2.CpuMean));
        Assert.True(double.IsNaN(h2.CpuP95));
        Assert.Equal(30, h2.MemoryMean);
    }

    [Fact]
    public void HourlyStore_SaveLoadRoundTrip()
    {
        Assert.False(Directory.Exists(_dir));
        var store = new HourlyStore(_dir);
        foreach (var s in SyntheticTelemetry.Generate(Start, TimeSpan.FromMinutes(10), 12, i => i * 5, i => 20 + i))
            store.Add(s);
        store.Save();
        Assert.True(File.Exists(Path.Combine(_dir, "hourly.json")));
        Assert.False(File.Exists(Path.Combine(_dir, "hourly.json.tmp")));

        var reloaded = new HourlyStore(_dir).Load();
        Assert.Equal(store.Load(), reloaded);
        Assert.Equal(TimeSpan.FromHours(2), reloaded[0].HourStart.Offset);
    }

    [Fact]
    public void HourlyStore_RoundTripPreservesMissingAsNaN()
    {
        var store = new HourlyStore(_dir);
        foreach (var s in SyntheticTelemetry.WithGap(SyntheticTelemetry.Generate(Start, TimeSpan.FromMinutes(1), 3, _ => 50, _ => 30), 0, 2))
            store.Add(s);
        store.Save();
        var h = Assert.Single(new HourlyStore(_dir).Load());
        Assert.True(double.IsNaN(h.CpuP95));
    }

    [Fact]
    public void HourlyStore_RestartMidHourCombinesWithFile()
    {
        var first = new HourlyStore(_dir);
        foreach (var s in SyntheticTelemetry.Generate(Start, TimeSpan.FromMinutes(1), 10, _ => 10, _ => 10)) first.Add(s);
        first.Save();

        var second = new HourlyStore(_dir);
        foreach (var s in SyntheticTelemetry.Generate(Start.AddMinutes(30), TimeSpan.FromMinutes(1), 10, _ => 30, _ => 10)) second.Add(s);
        second.Save();
        second.Save(); // saving twice must not double count

        var h = Assert.Single(new HourlyStore(_dir).Load());
        Assert.Equal(20, h.Samples);
        Assert.Equal(20, h.CpuMean);
        Assert.Equal(30, h.CpuP95);
    }

    [Fact]
    public void HourlyStore_RetentionDropsOldHours()
    {
        var store = new HourlyStore(_dir, retentionDays: 2);
        // one sample per day for 5 days
        foreach (var s in SyntheticTelemetry.Generate(Start, TimeSpan.FromDays(1), 5, i => i, _ => 10)) store.Add(s);
        store.Save();
        var hours = new HourlyStore(_dir, retentionDays: 2).Load();
        Assert.Equal(new[] { Start.AddDays(2), Start.AddDays(3), Start.AddDays(4) }, hours.Select(h => h.HourStart));
    }

    // ---- SpcCalculator ----

    [Fact]
    public void Spc_ComputesLimitsOnKnownData()
    {
        // 2,4,4,4,5,5,7,9: mean 5, sample sd sqrt(32/7)
        var l = SpcCalculator.Compute(new double[] { 2, 4, 4, 4, 5, 5, 7, 9 });
        double sd = Math.Sqrt(32.0 / 7);
        Assert.Equal(5, l.Mean, 9);
        Assert.Equal(sd, l.Sigma, 9);
        Assert.Equal(0, l.Lower);          // 5 - 3*2.138 < 0 -> clamped
        Assert.Equal(5 + 3 * sd, l.Upper, 9);
        Assert.Equal(8, l.Samples);

        var l2 = SpcCalculator.Compute(new double[] { 50, 52, 48, 50 });
        Assert.Equal(50 - 3 * l2.Sigma, l2.Lower, 9);
    }

    [Fact]
    public void Spc_FewerThanTwoValuesHasZeroSigma()
    {
        var one = SpcCalculator.Compute(new double[] { 42 });
        Assert.Equal(new ControlLimits(42, 0, 42, 42, 1), one);
        Assert.Equal(0, SpcCalculator.Compute(Array.Empty<double>()).Samples);
    }

    [Fact]
    public void Spc_IgnoresGapsFromSyntheticSamples()
    {
        var samples = SyntheticTelemetry.WithGap(SyntheticTelemetry.Generate(Start, TimeSpan.FromMinutes(1), 6, i => 10 + i, _ => 0), 2, 3);
        var values = samples.Where(s => s.Cpu.IsUsable).Select(s => s.Cpu.Value!.Value);
        var l = SpcCalculator.Compute(values);
        Assert.Equal(4, l.Samples);
        Assert.Equal((10 + 11 + 14 + 15) / 4.0, l.Mean, 9);
    }

    private static readonly ControlLimits Unit = new(Mean: 50, Sigma: 10, Lower: 20, Upper: 80, Samples: 100);

    // Alternating around the mean inside 1σ: nothing should fire.
    private static double[] Quiet(int n) => Enumerable.Range(0, n).Select(i => i % 2 == 0 ? 55.0 : 45.0).ToArray();

    [Fact]
    public void WesternElectric_QuietDataHasNoViolations()
        => Assert.Empty(SpcCalculator.WesternElectricViolations(Quiet(20), Unit));

    [Fact]
    public void WesternElectric_Rule1_PointBeyond3Sigma()
    {
        var v = Quiet(10); v[4] = 81; v[7] = 19;
        Assert.Equal(new[] { 4, 7 }, SpcCalculator.WesternElectricViolations(v, Unit));
    }

    [Fact]
    public void WesternElectric_Rule2_TwoOfThreeBeyond2Sigma()
    {
        var v = Quiet(10); v[3] = 72; v[5] = 75; // indices 3..5 window, both high side
        Assert.Equal(new[] { 3, 5 }, SpcCalculator.WesternElectricViolations(v, Unit));

        var opposite = Quiet(10); opposite[3] = 72; opposite[4] = 28; // opposite sides: no rule 2
        Assert.Empty(SpcCalculator.WesternElectricViolations(opposite, Unit));
    }

    [Fact]
    public void WesternElectric_Rule3_FourOfFiveBeyond1Sigma()
    {
        var v = Quiet(12);
        v[2] = 38; v[3] = 39; v[4] = 45; v[5] = 38; v[6] = 37; // 4 of 5 below 40
        Assert.Equal(new[] { 2, 3, 5, 6 }, SpcCalculator.WesternElectricViolations(v, Unit));
    }

    [Fact]
    public void WesternElectric_Rule4_EightInARowSameSide()
    {
        var v = Quiet(14);
        v[2] = 45; v[11] = 45;                  // bracket the run below the mean
        for (int i = 3; i < 11; i++) v[i] = 52; // 8 points just above the mean
        Assert.Equal(Enumerable.Range(3, 8), SpcCalculator.WesternElectricViolations(v, Unit));

        var seven = Quiet(14);
        seven[2] = 45; seven[10] = 45;
        for (int i = 3; i < 10; i++) seven[i] = 52;
        Assert.Empty(SpcCalculator.WesternElectricViolations(seven, Unit));
    }

    // ---- HeatmapBuilder ----

    [Fact]
    public void Heatmap_PlacesMaxP95PerCellInOwnOffset()
    {
        var store = new HourlyStore(_dir, retentionDays: 30);
        // Monday 10:00 (+02:00) and the same slot a week later; plus a sample at 23:30 UTC on Sunday.
        foreach (var s in SyntheticTelemetry.Generate(Start, TimeSpan.FromMinutes(1), 10, _ => 20, _ => 60)) store.Add(s);
        foreach (var s in SyntheticTelemetry.Generate(Start.AddDays(7), TimeSpan.FromMinutes(1), 10, _ => 70, _ => 50)) store.Add(s);
        var sundayUtc = new DateTimeOffset(2026, 1, 4, 23, 30, 0, TimeSpan.Zero);
        foreach (var s in SyntheticTelemetry.Generate(sundayUtc, TimeSpan.FromMinutes(1), 5, _ => 33, _ => 44)) store.Add(s);

        var cpu = HeatmapBuilder.Build(store.Load(), "cpu");
        Assert.Equal("cpu", cpu.Metric);
        Assert.Equal(7, cpu.Cells.GetLength(0));
        Assert.Equal(24, cpu.Cells.GetLength(1));
        Assert.Equal(70, cpu.Cells[(int)DayOfWeek.Monday, 10]);
        Assert.Equal(33, cpu.Cells[(int)DayOfWeek.Sunday, 23]); // UTC hour, not shifted to +02:00
        Assert.Null(cpu.Cells[(int)DayOfWeek.Monday, 1]);
        Assert.Null(cpu.Cells[(int)DayOfWeek.Tuesday, 10]);

        var mem = HeatmapBuilder.Build(store.Load(), "memory");
        Assert.Equal(60, mem.Cells[(int)DayOfWeek.Monday, 10]);
        Assert.Equal(44, mem.Cells[(int)DayOfWeek.Sunday, 23]);
    }

    [Fact]
    public void Heatmap_MissingP95StaysNull()
    {
        var store = new HourlyStore(_dir);
        foreach (var s in SyntheticTelemetry.WithGap(SyntheticTelemetry.Generate(Start, TimeSpan.FromMinutes(1), 3, _ => 50, _ => 30), 0, 2))
            store.Add(s);
        var cpu = HeatmapBuilder.Build(store.Load(), "cpu");
        Assert.Null(cpu.Cells[(int)DayOfWeek.Monday, 10]);
        Assert.Equal(30, HeatmapBuilder.Build(store.Load(), "memory").Cells[(int)DayOfWeek.Monday, 10]);
    }

    [Fact]
    public void Heatmap_RejectsUnknownMetric()
        => Assert.Throws<ArgumentException>(() => HeatmapBuilder.Build(Array.Empty<HourlyAggregate>(), "gpu"));
}
