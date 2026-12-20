using System.Text.Json;
using System.Text.Json.Serialization;
using LocalPulse.Core.Telemetry;

namespace LocalPulse.Core.Baseline;

/// <summary>
/// Opt-in local store of hourly aggregates (<c>hourly.json</c> in <c>directory</c>).
/// Only usable readings are counted; a metric with no usable readings in an hour has
/// NaN mean/p95 (missing, never zero). Hours are keyed by the sample time truncated to
/// the hour, keeping the sample's offset.
///
/// If the file already holds an hour that this instance also collects (e.g. the app restarted
/// mid-hour), the two are combined: sample-weighted means and the larger p95 (conservative).
/// </summary>
public sealed class HourlyStore
{
    public const string FileName = "hourly.json";

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    private readonly string _directory;
    private readonly int _retentionDays;
    private readonly object _gate = new();
    private readonly Dictionary<DateTimeOffset, Bucket> _buckets = new();
    private Dictionary<DateTimeOffset, HourlyAggregate>? _fileBase;

    public HourlyStore(string directory, int retentionDays = 30)
    {
        if (string.IsNullOrWhiteSpace(directory)) throw new ArgumentException("directory required", nameof(directory));
        if (retentionDays < 1) throw new ArgumentOutOfRangeException(nameof(retentionDays));
        _directory = directory;
        _retentionDays = retentionDays;
    }

    public string FilePath => Path.Combine(_directory, FileName);

    public void Add(SystemSample sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        bool cpu = sample.Cpu.IsUsable, mem = sample.MemoryPercent.IsUsable;
        if (!cpu && !mem) return;
        var hour = TruncateToHour(sample.Time);
        lock (_gate)
        {
            if (!_buckets.TryGetValue(hour, out var b)) _buckets[hour] = b = new Bucket(hour);
            b.Samples++;
            if (cpu) b.Cpu.Add(sample.Cpu.Value!.Value);
            if (mem) b.Memory.Add(sample.MemoryPercent.Value!.Value);
        }
    }

    public IReadOnlyList<HourlyAggregate> Load()
    {
        lock (_gate) return ApplyRetention(Merged());
    }

    public void Save()
    {
        lock (_gate)
        {
            var data = ApplyRetention(Merged());
            Directory.CreateDirectory(_directory);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(data, Json));
            File.Move(tmp, FilePath, overwrite: true);
        }
    }

    public static DateTimeOffset TruncateToHour(DateTimeOffset t)
        => new(t.Year, t.Month, t.Day, t.Hour, 0, 0, t.Offset);

    /// <summary>Nearest-rank percentile (p in 0..100). NaN for an empty list.</summary>
    public static double NearestRank(IReadOnlyList<double> values, double p)
    {
        if (values.Count == 0) return double.NaN;
        var sorted = values.OrderBy(v => v).ToArray();
        int rank = (int)Math.Ceiling(p / 100.0 * sorted.Length);
        return sorted[Math.Clamp(rank, 1, sorted.Length) - 1];
    }

    private List<HourlyAggregate> Merged()
    {
        var result = new Dictionary<DateTimeOffset, HourlyAggregate>(FileBase());
        foreach (var (hour, b) in _buckets)
        {
            var agg = b.ToAggregate();
            result[hour] = result.TryGetValue(hour, out var old) ? Combine(old, agg) : agg;
        }
        return result.Values.OrderBy(h => h.HourStart).ToList();
    }

    private IReadOnlyList<HourlyAggregate> ApplyRetention(List<HourlyAggregate> hours)
    {
        if (hours.Count == 0) return hours;
        var newest = hours.Max(h => h.HourStart);
        var cutoff = newest - TimeSpan.FromDays(_retentionDays);
        return hours.Where(h => h.HourStart >= cutoff).ToList();
    }

    private Dictionary<DateTimeOffset, HourlyAggregate> FileBase()
    {
        if (_fileBase is not null) return _fileBase;
        _fileBase = new();
        try
        {
            if (File.Exists(FilePath))
            {
                var items = JsonSerializer.Deserialize<List<HourlyAggregate>>(File.ReadAllText(FilePath), Json);
                foreach (var h in items ?? new()) _fileBase[h.HourStart] = h;
            }
        }
        catch (JsonException) { /* corrupt file: start fresh rather than crash; it is overwritten on Save */ }
        return _fileBase;
    }

    private static HourlyAggregate Combine(HourlyAggregate a, HourlyAggregate b)
    {
        static double Mean(double x, double y, int nx, int ny) =>
            !double.IsFinite(x) ? y : !double.IsFinite(y) ? x : (x * nx + y * ny) / Math.Max(1, nx + ny);
        static double Max(double x, double y) =>
            !double.IsFinite(x) ? y : !double.IsFinite(y) ? x : Math.Max(x, y);
        return new HourlyAggregate(a.HourStart, a.Samples + b.Samples,
            Mean(a.CpuMean, b.CpuMean, a.Samples, b.Samples), Max(a.CpuP95, b.CpuP95),
            Mean(a.MemoryMean, b.MemoryMean, a.Samples, b.Samples), Max(a.MemoryP95, b.MemoryP95));
    }

    private sealed class Bucket(DateTimeOffset hour)
    {
        public int Samples;
        public List<double> Cpu { get; } = new();
        public List<double> Memory { get; } = new();

        public HourlyAggregate ToAggregate() => new(hour, Samples,
            Cpu.Count > 0 ? Cpu.Average() : double.NaN, NearestRank(Cpu, 95),
            Memory.Count > 0 ? Memory.Average() : double.NaN, NearestRank(Memory, 95));
    }
}
