using LocalPulse.Core.Attribution;
using LocalPulse.Core.Telemetry;
using Xunit;

namespace LocalPulse.Tests;

public class AttributionTests
{
    private static readonly DateTimeOffset T0 = DateTimeOffset.FromUnixTimeSeconds(1_000_000);
    private static readonly TimeSpan Iv = TimeSpan.FromSeconds(3);

    private static Metric V(double v, string unit = "bytes") => Metric.Valid(v, unit, "test", T0, Iv);
    private static Metric Na(string unit = "bytes") => Metric.Unavailable(unit, "test", T0, Iv);

    private static ProcessSample P(int pid, string name, string? path, double? cpu, double? ws, double? pb) => new()
    {
        Pid = pid,
        Name = name,
        ExecutablePath = path,
        Cpu = cpu is { } c ? V(c, "percent") : Metric.WarmingUp("percent", "test", T0, Iv),
        WorkingSet = ws is { } w ? V(w) : Na(),
        PrivateBytes = pb is { } p ? V(p) : Na(),
    };

    private static AppGroup G(string name, double? cpu, double? pb = null)
        => new("name:" + name, name, Array.Empty<ProcessSample>(), cpu, null, pb);

    // ---- AppGrouper ----

    [Fact]
    public void Groups_by_path_case_insensitively_and_sums_usable_values()
    {
        var groups = AppGrouper.Group(new[]
        {
            P(1, "chrome", @"C:\Program Files\Google\Chrome\chrome.exe", 10, 100, 50),
            P(2, "chrome", @"C:\PROGRAM FILES\Google\Chrome\CHROME.EXE", 5, 200, 70),
            P(3, "chrome", @"D:\portable\chrome.exe", 1, 10, 5),
        });

        Assert.Equal(2, groups.Count);
        var main = groups[0];
        Assert.Equal(@"c:\program files\google\chrome\chrome.exe", main.Key);
        Assert.Equal("Chrome", main.DisplayName);
        Assert.Equal(2, main.Members.Count);
        Assert.Equal(15, main.CpuPercent);
        Assert.Equal(300, main.WorkingSetBytes);
        Assert.Equal(120, main.PrivateBytes);
    }

    [Fact]
    public void Falls_back_to_name_key_and_keeps_name_when_no_path()
    {
        var groups = AppGrouper.Group(new[]
        {
            P(1, "System", null, 1, 10, 10),
            P(2, "system", null, 2, 10, 10),
        });

        var g = Assert.Single(groups);
        Assert.Equal("name:system", g.Key);
        Assert.Equal("System", g.DisplayName);
        Assert.Equal(3, g.CpuPercent);
    }

    [Fact]
    public void Totals_are_null_when_no_member_is_usable_and_partial_sums_skip_missing()
    {
        var groups = AppGrouper.Group(new[]
        {
            P(1, "a", null, null, null, null),
            P(2, "a", null, null, 40, null),
            P(3, "b", null, 7, null, 900),
        });

        var a = groups.Single(g => g.Key == "name:a");
        Assert.Null(a.CpuPercent);
        Assert.Null(a.PrivateBytes);
        Assert.Equal(40, a.WorkingSetBytes);
        // b has private bytes, so it sorts first; a (null) sorts last.
        Assert.Equal("name:b", groups[0].Key);
        Assert.Equal("name:a", groups[^1].Key);
    }

    [Fact]
    public void Orders_by_private_bytes_descending()
    {
        var groups = AppGrouper.Group(new[]
        {
            P(1, "small", null, 0, 0, 10),
            P(2, "big", null, 0, 0, 1000),
            P(3, "mid", null, 0, 0, 100),
        });
        Assert.Equal(new[] { "big", "mid", "small" }, groups.Select(g => g.DisplayName));
    }

    [Fact]
    public void Friendly_name_handles_both_separators()
    {
        Assert.Equal("Code", AppGrouper.FriendlyName(@"C:\x\code.exe", "code"));
        Assert.Equal("Firefox", AppGrouper.FriendlyName("/usr/lib/firefox", "firefox"));
        Assert.Equal("raw", AppGrouper.FriendlyName(null, "raw"));
    }

    // ---- ReceiptLedger ----

    [Fact]
    public void Receipts_accumulate_machine_cpu_seconds_peak_and_average()
    {
        var ledger = new ReceiptLedger(logicalProcessors: 4);
        ledger.Record(new[] { G("a", 50, 100), G("b", 10, 500) }, T0, TimeSpan.FromSeconds(2));
        ledger.Record(new[] { G("a", 25, 300), G("b", null, 200) }, T0.AddSeconds(2), TimeSpan.FromSeconds(2));

        var r = ledger.Receipts;
        Assert.Equal(new[] { "name:a", "name:b" }, r.Select(x => x.Key));

        var a = r[0];
        // 0.5*2*4 + 0.25*2*4 = 4 + 2
        Assert.Equal(6.0, a.CpuSeconds, 9);
        Assert.Equal(300, a.PeakPrivateBytes);
        Assert.Equal(37.5, a.AverageCpuPercent, 9);
        Assert.Equal(T0, a.FirstSeen);
        Assert.Equal(T0.AddSeconds(2), a.LastSeen);

        var b = r[1];
        Assert.Equal(0.8, b.CpuSeconds, 9);       // null CPU is not counted
        Assert.Equal(10, b.AverageCpuPercent, 9); // average only over usable observations
        Assert.Equal(500, b.PeakPrivateBytes);
        Assert.Equal(T0.AddSeconds(2), b.LastSeen);
    }

    [Fact]
    public void Empty_ledger_has_no_receipts()
    {
        Assert.Empty(new ReceiptLedger(2).Receipts);
    }

    // ---- SpikeRecorder ----

    private static readonly AppGroup[] Busy =
    {
        G("a", 40), G("b", 30), G("c", 20), G("d", 5), G("e", null),
    };

    [Fact]
    public void Spike_starts_on_crossing_and_records_top_three_usable()
    {
        var rec = new SpikeRecorder();
        rec.Observe(T0, 50, Busy);
        Assert.Empty(rec.Marks);

        rec.Observe(T0.AddSeconds(1), 85, Busy);
        var m = Assert.Single(rec.Marks);
        Assert.Equal(85, m.Cpu);
        Assert.Equal(new[] { "a", "b", "c" }, m.Top.Select(t => t.App));
    }

    [Fact]
    public void First_observation_above_threshold_starts_a_spike()
    {
        var rec = new SpikeRecorder();
        rec.Observe(T0, 90, Busy);
        Assert.Single(rec.Marks);
    }

    [Fact]
    public void Continuing_spike_updates_to_peak_contributors_without_new_mark()
    {
        var rec = new SpikeRecorder();
        rec.Observe(T0, 82, Busy);
        rec.Observe(T0.AddSeconds(1), 95, new[] { G("x", 90) });
        rec.Observe(T0.AddSeconds(2), 88, new[] { G("y", 80) });

        var m = Assert.Single(rec.Marks);
        Assert.Equal(95, m.Cpu);
        Assert.Equal(T0.AddSeconds(1), m.Time);
        Assert.Equal("x", Assert.Single(m.Top).App);

        rec.Observe(T0.AddSeconds(3), 40, Busy);
        rec.Observe(T0.AddSeconds(4), 81, Busy);
        Assert.Equal(2, rec.Marks.Count);
    }

    [Fact]
    public void Null_cpu_never_starts_or_breaks_a_spike()
    {
        var rec = new SpikeRecorder();
        rec.Observe(T0, null, Busy);
        Assert.Empty(rec.Marks);

        rec.Observe(T0.AddSeconds(1), 85, Busy);
        rec.Observe(T0.AddSeconds(2), null, Busy);  // ignored, not a dip to 0
        rec.Observe(T0.AddSeconds(3), 86, Busy);
        Assert.Single(rec.Marks);
    }

    [Fact]
    public void Retention_drops_marks_older_than_six_minutes()
    {
        var rec = new SpikeRecorder();
        rec.Observe(T0, 90, Busy);
        rec.Observe(T0.AddSeconds(1), 10, Busy);
        rec.Observe(T0.AddMinutes(7), 90, Busy);

        var m = Assert.Single(rec.Marks);
        Assert.Equal(T0.AddMinutes(7), m.Time);
    }

    [Fact]
    public void Retention_keeps_at_most_fifty_marks()
    {
        var rec = new SpikeRecorder();
        for (int i = 0; i < 60; i++)
        {
            rec.Observe(T0.AddSeconds(i * 2), 90, Busy);
            rec.Observe(T0.AddSeconds(i * 2 + 1), 10, Busy);
        }
        Assert.Equal(50, rec.Marks.Count);
        Assert.Equal(T0.AddSeconds(20), rec.Marks[0].Time);
    }
}
