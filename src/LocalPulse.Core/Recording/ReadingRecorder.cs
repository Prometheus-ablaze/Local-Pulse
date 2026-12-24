using System.Globalization;
using System.Text;
using LocalPulse.Core.Analysis;
using LocalPulse.Core.Attribution;
using LocalPulse.Core.Telemetry;

namespace LocalPulse.Core.Recording;

/// <summary>What the recorder has on disk, for display.</summary>
public sealed record RecordingStatus(int Days, long Bytes, DateTimeOffset? LastSaved, string? Error);

/// <summary>
/// Saves readings to this PC as they are captured, as CSV files that open in Excel:
/// <list type="bullet">
/// <item><c>yyyy-MM-dd-readings.csv</c>: one row per system sample (every 3 s);</item>
/// <item><c>yyyy-MM-dd-apps.csv</c>: the largest apps once a minute, by CPU and by private memory.</item>
/// </list>
/// Rows are buffered and appended every <see cref="FlushInterval"/>, so a crash or power cut
/// loses at most that much. A missing reading is an empty cell, never 0. App names are saved;
/// file paths and window titles are not. Files older than <see cref="RetentionDays"/> are deleted.
///
/// If a file can't be written (Excel locks the one it has open) rows wait in memory, up to
/// <see cref="MaxPendingRows"/>, and are written once it is free.
/// </summary>
public sealed class ReadingRecorder
{
    public static readonly TimeSpan FlushInterval = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan AppsInterval = TimeSpan.FromMinutes(1);
    public const int RetentionDays = 14;
    public const int MaxPendingRows = 2400; // two hours of readings
    public const int AppsPerRanking = 8;

    public const string ReadingsHeader =
        "time_local,utc_offset,cpu_percent,memory_percent,memory_available_mib,commit_percent,hard_faults_per_sec," +
        "cpu_queue_threads,disk_busy_percent,disk_queue,gpu_percent,bottleneck,localpulse_private_mib";
    public const string AppsHeader = "time_local,utc_offset,app,processes,cpu_percent,private_mib";

    private readonly string _directory;
    private readonly object _gate = new();
    private readonly List<(string File, string Header, string Row)> _pending = new();
    private DateTimeOffset? _lastFlush;
    private DateTimeOffset? _lastApps;
    private DateOnly? _prunedOn;
    private RecordingStatus _status = new(0, 0, null, null);

    public ReadingRecorder(string directory)
    {
        _directory = directory;
        lock (_gate) Measure(null, null);
    }

    public RecordingStatus Status { get { lock (_gate) return _status; } }

    public void Add(SystemSample s, double? gpuPercent, BottleneckState? bottleneck, double? selfPrivateBytes)
    {
        double? commit = s.CommittedBytes.IsUsable && s.CommitLimit.IsUsable && s.CommitLimit.Value > 0
            ? 100 * s.CommittedBytes.Value / s.CommitLimit.Value : null;
        string row = string.Join(',', Stamp(s.Time),
            N(Usable(s.Cpu)), N(Usable(s.MemoryPercent)), N(Usable(s.FreeMemory) / MiB, 0), N(commit),
            N(Usable(s.HardFaultsPerSec)), N(Usable(s.ProcessorQueueLength), 0), N(Usable(s.DiskTimePercent)),
            N(Usable(s.DiskQueueLength), 2), N(gpuPercent),
            bottleneck is null or BottleneckState.InsufficientEvidence ? "" : bottleneck.ToString(),
            N(selfPrivateBytes / MiB, 0));
        lock (_gate)
        {
            Enqueue(FileFor(s.Time, "readings"), ReadingsHeader, row);
            _lastFlush ??= s.Time;
            // A clock moved backwards must not stop saving.
            if ((s.Time - _lastFlush.Value).Duration() >= FlushInterval) FlushLocked(s.Time);
        }
    }

    /// <summary>Record the leading apps; calls inside <see cref="AppsInterval"/> are ignored.</summary>
    public void AddApps(IReadOnlyList<AppGroup> apps, DateTimeOffset now)
    {
        lock (_gate)
        {
            if (apps.Count == 0 || (_lastApps is { } last && (now - last).Duration() < AppsInterval)) return;
            _lastApps = now;
            var leaders = apps.Where(a => a.CpuPercent > 0).OrderByDescending(a => a.CpuPercent).Take(AppsPerRanking)
                .Union(apps.Where(a => a.PrivateBytes > 0).OrderByDescending(a => a.PrivateBytes).Take(AppsPerRanking));
            foreach (var a in leaders)
                Enqueue(FileFor(now, "apps"), AppsHeader, string.Join(',', Stamp(now), Text(a.DisplayName),
                    a.Members.Count.ToString(CultureInfo.InvariantCulture), N(a.CpuPercent), N(a.PrivateBytes / MiB, 0)));
        }
    }

    /// <summary>Write everything still in memory.</summary>
    public void Flush(DateTimeOffset now) { lock (_gate) FlushLocked(now); }

    /// <summary>Delete every recording file, and nothing else in the folder.</summary>
    public void DeleteAll()
    {
        lock (_gate)
        {
            _pending.Clear();
            string? error = null;
            foreach (var f in Files())
            {
                try { f.Delete(); }
                catch (Exception ex) { error = $"Couldn't delete {f.Name}: {ex.Message}"; }
            }
            Measure(null, error);
        }
    }

    private void Enqueue(string file, string header, string row)
    {
        _pending.Add((file, header, row));
        if (_pending.Count > MaxPendingRows) _pending.RemoveRange(0, _pending.Count - MaxPendingRows);
    }

    private void FlushLocked(DateTimeOffset now)
    {
        _lastFlush = now;
        string? error = null;
        bool saved = false;
        try { Directory.CreateDirectory(_directory); }
        catch (Exception ex) { error = ex.Message; }

        foreach (var file in error is null ? _pending.GroupBy(p => p.File).ToList() : new())
        {
            try
            {
                string path = Path.Combine(_directory, file.Key);
                using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
                var text = new StringBuilder();
                // The byte-order mark makes Excel read accented app names correctly.
                if (stream.Position == 0) text.Append('\uFEFF').Append(file.First().Header).Append("\r\n");
                foreach (var p in file) text.Append(p.Row).Append("\r\n");
                stream.Write(Encoding.UTF8.GetBytes(text.ToString()));
                _pending.RemoveAll(p => p.File == file.Key);
                saved = true;
            }
            catch (Exception ex) { error = $"{ex.Message} Readings are kept in memory and saved when the file is free."; }
        }

        var today = DateOnly.FromDateTime(now.DateTime);
        if (_prunedOn != today) { Prune(today); _prunedOn = today; }
        Measure(saved ? now : _status.LastSaved, error);
    }

    private void Prune(DateOnly today)
    {
        foreach (var f in Files())
            if (DayOf(f) is { } day && day <= today.AddDays(-RetentionDays))
                try { f.Delete(); } catch { /* tried again tomorrow */ }
    }

    private void Measure(DateTimeOffset? lastSaved, string? error)
    {
        var files = Files();
        _status = new RecordingStatus(files.Select(DayOf).Distinct().Count(), files.Sum(f => f.Length), lastSaved, error);
    }

    /// <summary>Only files this class names: a dated .csv ending in -readings or -apps.</summary>
    private List<FileInfo> Files()
    {
        try
        {
            var dir = new DirectoryInfo(_directory);
            if (!dir.Exists) return new();
            return dir.GetFiles("*.csv")
                .Where(f => DayOf(f) is not null && (f.Name[10..] is "-readings.csv" or "-apps.csv")).ToList();
        }
        catch { return new(); }
    }

    private static DateOnly? DayOf(FileInfo f)
        => f.Name.Length > 10 && DateOnly.TryParseExact(f.Name[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    private const double MiB = 1048576.0;
    private static string FileFor(DateTimeOffset t, string kind) => t.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + $"-{kind}.csv";
    private static string Stamp(DateTimeOffset t) => t.ToString("yyyy-MM-dd HH:mm:ss,zzz", CultureInfo.InvariantCulture);
    private static double? Usable(Metric m) => m.IsUsable ? m.Value : null;
    private static string N(double? v, int digits = 1)
        => v is { } x && double.IsFinite(x) ? Math.Round(x, digits).ToString(CultureInfo.InvariantCulture) : "";

    /// <summary>Quote a name, and stop Excel from running one that looks like a formula.</summary>
    private static string Text(string s)
    {
        if (s.Length > 0 && "=+-@".Contains(s[0])) s = "'" + s;
        return s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
    }
}
