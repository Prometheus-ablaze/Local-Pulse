using LocalPulse.Core.Analysis;
using LocalPulse.Core.Attribution;
using LocalPulse.Core.Recording;
using LocalPulse.Core.Telemetry;
using Xunit;

namespace LocalPulse.Tests;

public sealed class RecorderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "lp-rec-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset T0 = new(2026, 12, 24, 9, 0, 0, TimeSpan.FromHours(-5));
    private static readonly TimeSpan Fast = TimeSpan.FromSeconds(3);

    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

    private static SystemSample Sample(DateTimeOffset t, double? cpu = 12.34) => new()
    {
        Time = t,
        Cpu = cpu is { } c ? Metric.Valid(c, "percent", "t", t, Fast) : Metric.Unavailable("percent", "t", t, Fast),
        MemoryPercent = Metric.Valid(80, "percent", "t", t, Fast),
        TotalMemory = Metric.Valid(8 * 1073741824.0, "bytes", "t", t, Fast),
        FreeMemory = Metric.Valid(1024 * 1048576.0, "bytes", "t", t, Fast),
    };

    private string[] Lines(string file) => File.ReadAllLines(Path.Combine(_dir, file));

    [Fact]
    public void Saves_while_capturing_without_being_asked()
    {
        var r = new ReadingRecorder(_dir);
        for (int i = 0; i <= 5; i++) r.Add(Sample(T0.AddSeconds(3 * i)), 7, BottleneckState.Idle, 90 * 1048576.0);

        var lines = Lines("2026-12-24-readings.csv");
        Assert.Equal(ReadingRecorder.ReadingsHeader, lines[0].TrimStart('\uFEFF'));
        Assert.Equal(7, lines.Length); // header + 6 readings, no explicit Flush
        Assert.Equal("2026-12-24 09:00:00,-05:00,12.3,80,1024,,,,,,7,Idle,90", lines[1]);
        Assert.Equal(lines[0].Split(',').Length, lines[1].Split(',').Length);
        Assert.Equal(1, r.Status.Days);
        Assert.NotNull(r.Status.LastSaved);
    }

    [Fact]
    public void Missing_reading_is_an_empty_cell_not_zero()
    {
        var r = new ReadingRecorder(_dir);
        r.Add(Sample(T0, cpu: null), null, null, null);
        r.Flush(T0);
        Assert.StartsWith("2026-12-24 09:00:00,-05:00,,80,", Lines("2026-12-24-readings.csv")[1]);
    }

    [Fact]
    public void Continues_the_same_file_after_a_restart_and_starts_a_new_one_each_day()
    {
        var first = new ReadingRecorder(_dir); first.Add(Sample(T0), null, null, null); first.Flush(T0);
        var second = new ReadingRecorder(_dir);
        second.Add(Sample(T0.AddMinutes(5)), null, null, null);
        second.Add(Sample(T0.AddDays(1)), null, null, null);
        second.Flush(T0.AddDays(1));

        Assert.Equal(3, Lines("2026-12-24-readings.csv").Length); // one header only
        Assert.Equal(2, Lines("2026-12-25-readings.csv").Length);
    }

    [Fact]
    public void A_locked_file_loses_nothing()
    {
        var r = new ReadingRecorder(_dir);
        r.Add(Sample(T0), null, null, null); r.Flush(T0);
        using (new FileStream(Path.Combine(_dir, "2026-12-24-readings.csv"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            r.Add(Sample(T0.AddSeconds(3)), null, null, null); r.Flush(T0.AddSeconds(3));
            Assert.NotNull(r.Status.Error);
        }
        r.Flush(T0.AddSeconds(6));
        Assert.Null(r.Status.Error);
        Assert.Equal(3, Lines("2026-12-24-readings.csv").Length);
    }

    [Fact]
    public void Old_recordings_go_but_other_files_stay()
    {
        Directory.CreateDirectory(_dir);
        string Old(string n) { var p = Path.Combine(_dir, n); File.WriteAllText(p, "x"); return p; }
        var expired = Old("2026-12-10-readings.csv"); var kept = Old("2026-12-11-apps.csv");
        var mine = Old("2026-01-01-notes.csv"); var other = Old("thesis.csv");

        var r = new ReadingRecorder(_dir);
        r.Add(Sample(T0), null, null, null); r.Flush(T0);
        Assert.False(File.Exists(expired));
        Assert.True(File.Exists(kept));

        r.DeleteAll();
        Assert.False(File.Exists(kept));
        Assert.True(File.Exists(mine) && File.Exists(other));
        Assert.Equal(0, r.Status.Days);
    }

    [Fact]
    public void Apps_are_saved_once_a_minute_with_safe_names()
    {
        AppGroup App(string name, double cpu, double mib) => new("k:" + name, name, new[] { new ProcessSample { Pid = 1, Name = name } }, cpu, null, mib * 1048576.0);
        var r = new ReadingRecorder(_dir);
        var apps = new[] { App("Chrome", 5, 900), App("=cmd, \"x\"", 1, 10) };
        r.AddApps(apps, T0); r.AddApps(apps, T0.AddSeconds(10)); r.AddApps(apps, T0.AddSeconds(60));
        r.Flush(T0.AddSeconds(60));

        var lines = Lines("2026-12-24-apps.csv");
        Assert.Equal(5, lines.Length);
        Assert.Equal("2026-12-24 09:00:00,-05:00,Chrome,1,5,900", lines[1]);
        Assert.Contains("\"'=cmd, \"\"x\"\"\"", lines[2]);
    }
}
