using LocalPulse.Core.Baseline;
using LocalPulse.Core.Replay;
using Xunit;

namespace LocalPulse.Tests;

public class BaselineTrackerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 15, 30, 0, TimeSpan.Zero);

    /// <summary>Completed hours ending just before the current hour, with CPU mean cpu(i).</summary>
    private static List<HourlyAggregate> Hours(int count, Func<int, double> cpu, double memory = 50, int samples = 1200)
    {
        var current = HourlyStore.TruncateToHour(Now);
        return Enumerable.Range(0, count)
            .Select(i => new HourlyAggregate(current.AddHours(-(count - i)), samples, cpu(i), cpu(i) + 5, memory, memory + 2))
            .ToList();
    }

    private static HourlyAggregate CurrentHour(double cpu, double memory = 50, int samples = 600)
        => new(HourlyStore.TruncateToHour(Now), samples, cpu, cpu + 5, memory, memory + 2);

    [Fact]
    public void FewerThanADayOfHoursMakesNoComparison()
    {
        var hours = Hours(10, i => 20);
        hours.Add(CurrentHour(95));
        var insight = BaselineTracker.Analyze(hours, Now);

        Assert.Equal(10, insight.HoursRecorded);
        Assert.Null(insight.CpuLimits);
        Assert.Empty(insight.Findings);
        Assert.Contains("10 of 24 hours", insight.Summary);
    }

    [Fact]
    public void HoursWithTooFewSamplesDoNotCount()
    {
        var hours = Hours(30, i => 20, samples: BaselineTracker.MinSamplesPerHour - 1);
        var insight = BaselineTracker.Analyze(hours, Now);
        Assert.Equal(0, insight.HoursRecorded);
    }

    [Fact]
    public void NormalHourIsWithinRange()
    {
        var hours = Hours(48, i => 20 + (i % 5));
        hours.Add(CurrentHour(22));
        var insight = BaselineTracker.Analyze(hours, Now);

        Assert.NotNull(insight.CpuLimits);
        Assert.Empty(insight.Findings);
        Assert.Contains("within this PC's normal range", insight.Summary);
        Assert.Equal(22, insight.CurrentCpuMean);
    }

    [Fact]
    public void HourAboveUpperLimitIsFlaggedWithNumbers()
    {
        var hours = Hours(48, i => 20 + (i % 5));
        hours.Add(CurrentHour(80));
        var insight = BaselineTracker.Analyze(hours, Now);

        var finding = Assert.Single(insight.Findings);
        Assert.Contains("CPU this hour (average 80%) is above", finding);
        Assert.Contains("from 48 hours", finding);
        Assert.Contains("not the same as a problem", insight.Summary);
        Assert.DoesNotContain("faster", insight.Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MissingHoursAreSkippedNotZero()
    {
        var hours = Hours(48, i => i % 6 == 0 ? double.NaN : 30);
        hours.Add(CurrentHour(30));
        var insight = BaselineTracker.Analyze(hours, Now);

        Assert.NotNull(insight.CpuLimits);
        Assert.Equal(30, insight.CpuLimits!.Mean, 6);
        Assert.Equal(40, insight.CpuLimits.Samples);
    }

    [Fact]
    public void CurrentHourWithTooFewSamplesIsNotCompared()
    {
        var hours = Hours(48, i => 20);
        hours.Add(CurrentHour(95, samples: 10));
        var insight = BaselineTracker.Analyze(hours, Now);

        Assert.Null(insight.CurrentCpuMean);
        Assert.Empty(insight.Findings);
        Assert.Contains("about 5 minutes", insight.Summary);
    }

    [Fact]
    public void HeatmapUsesCompletedHoursOnly()
    {
        var hours = Hours(30, i => 20);
        hours.Add(CurrentHour(90));
        var insight = BaselineTracker.Analyze(hours, Now);

        var cur = HourlyStore.TruncateToHour(Now);
        Assert.Equal(25, insight.CpuHeatmap.Cells[(int)cur.AddHours(-1).DayOfWeek, cur.AddHours(-1).Hour]);
        Assert.Null(insight.CpuHeatmap.Cells[(int)cur.DayOfWeek, cur.Hour]);
    }

    [Fact]
    public void TrackerSavesOnIntervalAndOnFlush()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lp-baseline-" + Guid.NewGuid());
        try
        {
            var store = new HourlyStore(dir);
            var tracker = new BaselineTracker(store, saveEvery: TimeSpan.FromMinutes(5));
            var start = new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);
            var samples = SyntheticTelemetry.Generate(start, TimeSpan.FromSeconds(3), 60, i => 40, i => 50);

            foreach (var s in samples.Take(10)) tracker.Add(s);
            Assert.False(File.Exists(store.FilePath)); // 27 s in: not due yet

            foreach (var s in samples.Skip(10)) tracker.Add(s);
            Assert.False(File.Exists(store.FilePath)); // 177 s in: still not due

            tracker.Flush();
            Assert.True(File.Exists(store.FilePath));
            Assert.Null(tracker.LastError);

            var reloaded = new HourlyStore(dir).Load();
            var hour = Assert.Single(reloaded);
            Assert.Equal(60, hour.Samples);
            Assert.Equal(40, hour.CpuMean, 6);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void TrackerSavesAutomaticallyWhenIntervalPasses()
    {
        var dir = Path.Combine(Path.GetTempPath(), "lp-baseline-" + Guid.NewGuid());
        try
        {
            var store = new HourlyStore(dir);
            var tracker = new BaselineTracker(store, saveEvery: TimeSpan.FromMinutes(1));
            var start = new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);
            foreach (var s in SyntheticTelemetry.Generate(start, TimeSpan.FromSeconds(3), 21, i => 40, i => 50))
                tracker.Add(s); // the 21st sample is 60 s after the first
            Assert.True(File.Exists(store.FilePath));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
