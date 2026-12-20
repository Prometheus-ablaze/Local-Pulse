using LocalPulse.Core.Analytics;
using LocalPulse.Core.Rules;
using LocalPulse.Core.Telemetry;
using Xunit;

namespace LocalPulse.Tests;

public class SeriesStatsTests
{
    private static readonly DateTimeOffset T0 = DateTimeOffset.FromUnixTimeSeconds(1_000_000);

    private static List<SeriesPoint> Series(params double?[] values)
        => values.Select((v, i) => new SeriesPoint(T0.AddSeconds(i * 3), v)).ToList();

    [Fact]
    public void Gaps_are_ignored_not_treated_as_zero()
    {
        var stats = SeriesStats.Compute(Series(50, null, 70, null), threshold: 85);

        Assert.Equal(2, stats.Count);
        Assert.Equal(60, stats.Mean);
        Assert.Equal(50, stats.Min);
        Assert.Null(stats.Current); // latest point is a gap
    }

    [Fact]
    public void Fraction_and_seconds_above_threshold()
    {
        // 5 points over 12 s; 2 of 5 at or above 85.
        var stats = SeriesStats.Compute(Series(10, 85, 90, 20, 30), threshold: 85);

        Assert.Equal(0.4, stats.FractionAbove!.Value, 3);
        Assert.Equal(12, stats.SpanSeconds, 3);
        Assert.Equal(4.8, stats.SecondsAbove, 3);
        Assert.Equal(90, stats.Max);
    }

    [Fact]
    public void P95_uses_nearest_rank()
    {
        var values = Enumerable.Range(1, 20).Select(i => (double?)i).ToArray();
        var stats = SeriesStats.Compute(Series(values), threshold: 85);
        Assert.Equal(19, stats.P95); // ceil(0.95 * 20) = 19th value
    }

    [Fact]
    public void Trend_needs_a_real_change()
    {
        Assert.Equal(Trend.Rising, SeriesStats.Compute(Series(10, 10, 12, 30, 40, 50), 85).Trend);
        Assert.Equal(Trend.Falling, SeriesStats.Compute(Series(60, 60, 40, 30, 20, 20), 85).Trend);
        Assert.Equal(Trend.Steady, SeriesStats.Compute(Series(40, 42, 41, 43, 42, 44), 85).Trend);
        Assert.Equal(Trend.Unknown, SeriesStats.Compute(Series(10, 90), 85).Trend);
    }

    [Fact]
    public void Since_trims_the_window()
    {
        var stats = SeriesStats.Compute(Series(90, 90, 10, 10), threshold: 85, since: T0.AddSeconds(6));
        Assert.Equal(10, stats.Max);
        Assert.Equal(2, stats.Count);
    }

    [Fact]
    public void All_gaps_yield_no_statistics()
    {
        var stats = SeriesStats.Compute(Series(null, null), threshold: 85);
        Assert.Equal(0, stats.Count);
        Assert.Null(stats.Mean);
        Assert.Null(stats.FractionAbove);
    }
}

public class ProcessGroupingTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_000_000);

    private static ProcessSample P(int pid, string name, double? cpu, double? priv, double ws) => new()
    {
        Pid = pid,
        Name = name,
        Cpu = cpu is { } c ? Metric.Valid(c, "percent", "t", Now, TimeSpan.Zero) : Metric.WarmingUp("percent", "t", Now, TimeSpan.Zero),
        PrivateBytes = priv is { } p ? Metric.Valid(p, "bytes", "t", Now, TimeSpan.Zero) : Metric.AccessDenied("bytes", "t", Now, TimeSpan.Zero),
        WorkingSet = Metric.Valid(ws, "bytes", "t", Now, TimeSpan.Zero),
    };

    [Fact]
    public void Groups_by_name_case_insensitively_and_sums_usable_values()
    {
        var groups = ProcessGrouping.ByName(new[]
        {
            P(1, "chrome", 2.0, 100, 300),
            P(2, "Chrome", null, 50, 200),
            P(3, "code", null, null, 400),
        }).ToDictionary(g => g.Name.ToLowerInvariant());

        Assert.Equal(2, groups["chrome"].Instances);
        Assert.Equal(2.0, groups["chrome"].CpuPercent);
        Assert.Equal(150, groups["chrome"].PrivateBytes);
        Assert.Equal(500, groups["chrome"].WorkingSetBytes);

        // No usable CPU or private bytes: stays null rather than becoming zero.
        Assert.Null(groups["code"].CpuPercent);
        Assert.Null(groups["code"].PrivateBytes);
    }
}

public class SelfExclusionTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1_000_000);

    [Fact]
    public void Excluded_pid_never_ranks_even_when_it_is_the_largest()
    {
        ProcessSample P(int pid, string name, double priv) => new()
        {
            Pid = pid, Name = name,
            PrivateBytes = Metric.Valid(priv, "bytes", "t", Now, TimeSpan.Zero),
            WorkingSet = Metric.Valid(priv, "bytes", "t", Now, TimeSpan.Zero),
        };

        var groups = ProcessGrouping.ByName(new[] { P(42, "LocalPulse", 900), P(7, "chrome", 300) }, excludePid: 42);

        var top = groups.OrderByDescending(g => g.PrivateBytes).First();
        Assert.Equal("chrome", top.Name);
        Assert.DoesNotContain(groups, g => g.Name == "LocalPulse");
    }
}

public class NarrativeTests
{
    private static SeriesStats Stats(double mean, double max, int count = 60, double? current = null)
        => new() { Mean = mean, Max = max, Min = 0, Count = count, Current = current ?? mean };

    private static Recommendation Advice(string id) => new()
    {
        Id = id, Level = RecommendationLevel.Attention, Title = "t", Evidence = "e", Action = "a", Note = "n",
    };

    [Fact]
    public void No_readings_waits()
    {
        var v = Narrative.Summarize(new NarrativeInput { WindowSeconds = 360 });
        Assert.Equal(VerdictTone.Waiting, v.Tone);
    }

    [Fact]
    public void Short_history_builds_a_baseline()
    {
        var v = Narrative.Summarize(new NarrativeInput
        {
            WindowSeconds = 360, ObservedSeconds = 12, Cpu = Stats(20, 30), Memory = Stats(60, 61),
        });
        Assert.Equal(VerdictTone.Waiting, v.Tone);
        Assert.Contains("30 seconds", v.Detail);
    }

    [Fact]
    public void Memory_advice_names_the_largest_app()
    {
        var v = Narrative.Summarize(new NarrativeInput
        {
            WindowSeconds = 360, ObservedSeconds = 360,
            Cpu = Stats(20, 40), Memory = Stats(88, 91),
            Advice = new[] { Advice("memory") },
            TopMemory = ("chrome", 3.0 * 1073741824.0),
        });
        Assert.Equal(VerdictTone.Review, v.Tone);
        Assert.Equal("Memory averaged 88% over the last 6 minutes.", v.Headline);
        Assert.Contains("chrome holds the most private memory (3.0 GiB)", v.Detail);
    }

    [Fact]
    public void A_brief_peak_is_not_a_problem()
    {
        var v = Narrative.Summarize(new NarrativeInput
        {
            WindowSeconds = 60, ObservedSeconds = 360, Cpu = Stats(30, 97), Memory = Stats(50, 55),
        });
        Assert.Equal(VerdictTone.Spike, v.Tone);
        Assert.Equal("CPU peaked at 97%, then eased off.", v.Headline);
    }

    [Fact]
    public void Calm_window_reports_averages_and_never_claims_a_speedup()
    {
        var v = Narrative.Summarize(new NarrativeInput
        {
            WindowSeconds = 180, ObservedSeconds = 360, Cpu = Stats(14, 40), Memory = Stats(58, 60),
            TopCpu = ("code", 6.2),
        });
        Assert.Equal(VerdictTone.Calm, v.Tone);
        Assert.Equal("Over the last 3 minutes, CPU averaged 14% and memory 58%. code is the busiest app at 6.2% of the whole PC.", v.Detail);
        Assert.DoesNotContain("faster", v.Detail + v.Headline, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(60, "the last minute")]
    [InlineData(180, "the last 3 minutes")]
    [InlineData(30, "the last 30 seconds")]
    public void Window_descriptions(double seconds, string expected)
        => Assert.Equal(expected, Narrative.DescribeWindow(seconds));
}
