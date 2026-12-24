using System.Management;
using LocalPulse.Core.Telemetry;

namespace LocalPulse.Core.Collection;

/// <summary>
/// Collects slow-cadence "Windows details": fixed drives, busiest GPU engine, and
/// (once) static hardware names. Faithful port of collector.ps1's CIM queries.
///
/// Every WMI/CIM query is run on a worker task with a bounded timeout (plan 2.4).
/// WMI calls can stall under COM/apartment pressure; a stalled query is abandoned,
/// recorded as an issue, and never blocks the monitor. Hardware names are cached on
/// first success. GPU busy% is computed by <see cref="GpuAggregation"/>: group engine
/// instances by engine type (stripping "pid_N_"), sum utilization per group, take the peak.
/// </summary>
public sealed class DetailCollector : IDisposable
{
    private static readonly TimeSpan QueryTimeout = TimeSpan.FromSeconds(6);

    private readonly ProcessCollector _processes = new();
    private HardwareInfo? _hardware;
    private readonly List<string> _staticIssues = new();

    public DetailSnapshot Collect(DateTimeOffset now, TimeSpan interval)
    {
        var issues = new List<string>();
        var hardware = EnsureHardware(issues);

        var drives = CollectDrives(issues);
        var gpu = CollectGpu(now, interval, issues);
        var (procs, procIssues) = _processes.Collect(now, interval);
        issues.AddRange(procIssues);

        return new DetailSnapshot
        {
            Time = now,
            Drives = drives,
            Processes = procs,
            Gpu = gpu,
            Issues = issues,
            Hardware = hardware,
        };
    }

    /// <summary>
    /// Queries whose worker task is still running. A timed-out WMI task cannot be cancelled,
    /// so instead of stacking a new task every tick we refuse to start another one for the
    /// same query until the previous one has finished (plan T3: no WMI task leak).
    /// </summary>
    private static readonly Dictionary<string, Task> InFlight = new();
    private static readonly object InFlightLock = new();

    /// <summary>
    /// Run a CIM query on a worker thread, projecting each row with <paramref name="project"/>,
    /// and give up after <see cref="QueryTimeout"/>. Returns null on timeout or failure so
    /// callers can record an availability issue rather than block. If the previous run of the
    /// same query is still in flight, no new task is started: returns null and records that
    /// the query is still busy in <paramref name="issues"/>.
    /// </summary>
    private static List<T>? RunQuery<T>(string query, Func<ManagementBaseObject, T?> project, List<string>? issues = null) where T : class
        => RunGuarded(query, issues, () =>
        {
            var rows = new List<T>();
            using var searcher = new ManagementObjectSearcher(query);
            using var collection = searcher.Get();
            foreach (ManagementBaseObject mo in collection)
            {
                using (mo)
                {
                    var projected = project(mo);
                    if (projected is not null) rows.Add(projected);
                }
            }
            return rows;
        });

    /// <summary>Same as <see cref="RunQuery{T}"/> but projects value types (e.g. tuples, doubles).</summary>
    private static List<T>? RunQueryStruct<T>(string query, Func<ManagementBaseObject, T> project, List<string>? issues = null) where T : struct
        => RunGuarded(query, issues, () =>
        {
            var rows = new List<T>();
            using var searcher = new ManagementObjectSearcher(query);
            using var collection = searcher.Get();
            foreach (ManagementBaseObject mo in collection)
            {
                using (mo) rows.Add(project(mo));
            }
            return rows;
        });

    /// <summary>
    /// Start <paramref name="work"/> for <paramref name="key"/> unless a previous run is still
    /// in flight, then wait up to <see cref="QueryTimeout"/>. Public so tests can exercise
    /// the in-flight guard without WMI.
    /// </summary>
    public static List<T>? RunGuarded<T>(string key, List<string>? issues, Func<List<T>> work, TimeSpan? timeout = null)
    {
        Task<List<T>> task;
        lock (InFlightLock)
        {
            if (InFlight.TryGetValue(key, out var previous) && !previous.IsCompleted)
            {
                issues?.Add($"WMI query still busy from an earlier attempt: {Describe(key)}");
                return null;
            }
            task = Task.Run(work);
            InFlight[key] = task;
        }

        try
        {
            return task.Wait(timeout ?? QueryTimeout) ? task.Result : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Short label for a query: the WMI class after FROM, or the whole key.</summary>
    private static string Describe(string query)
    {
        var idx = query.IndexOf(" FROM ", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return query;
        var rest = query[(idx + 6)..].Trim();
        var space = rest.IndexOf(' ');
        return space < 0 ? rest : rest[..space];
    }

    private HardwareInfo EnsureHardware(List<string> issues)
    {
        if (_hardware is not null)
        {
            issues.AddRange(_staticIssues);
            return _hardware;
        }

        var cpuRows = RunQuery("SELECT Name FROM Win32_Processor",
            mo => mo["Name"]?.ToString()?.Trim(), issues);
        string? cpu = cpuRows?.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s));
        if (cpuRows is null) _staticIssues.Add("CPU model unavailable");

        var gpuRows = RunQuery("SELECT Name FROM Win32_VideoController",
            mo => mo["Name"]?.ToString()?.Trim(), issues);
        if (gpuRows is null) _staticIssues.Add("GPU names unavailable");
        var gpus = (gpuRows ?? new List<string?>())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s!)
            .ToList();

        _hardware = new HardwareInfo { Cpu = cpu, Gpus = gpus };
        issues.AddRange(_staticIssues);
        return _hardware;
    }

    /// <summary>
    /// Fixed local drives via <see cref="DriveInfo"/>: the same figures as WMI's
    /// Win32_LogicalDisk (DriveType=3) Size and FreeSpace, without a WMI round trip.
    /// </summary>
    private static List<DriveSample> CollectDrives(List<string> issues)
    {
        var rows = new List<DriveSample>();
        DriveInfo[] drives;
        try { drives = DriveInfo.GetDrives(); }
        catch
        {
            issues.Add("Disk space unavailable");
            return rows;
        }

        foreach (var d in drives)
        {
            try
            {
                if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                rows.Add(new DriveSample
                {
                    Name = d.Name.TrimEnd('\\'),
                    Total = d.TotalSize,
                    Free = d.TotalFreeSpace,
                });
            }
            catch
            {
                // A drive can disappear or deny access between listing and reading; skip it.
            }
        }
        return rows;
    }

    private static Metric CollectGpu(DateTimeOffset now, TimeSpan interval, List<string> issues)
    {
        var rows = RunQueryStruct(
            "SELECT Name, UtilizationPercentage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine",
            mo => (Name: mo["Name"]?.ToString() ?? string.Empty, Utilization: ToDouble(mo["UtilizationPercentage"])),
            issues);

        var peak = rows is null ? null : GpuAggregation.BusiestEngine(rows);
        if (peak is not { } value)
        {
            issues.Add("GPU activity counter unavailable");
            return Metric.Unavailable("percent", "GPUEngine counter", now, interval);
        }
        return Metric.Valid(value, "percent", "GPUEngine counter", now, interval);
    }

    private static double ToDouble(object? value)
    {
        if (value is null) return 0;
        try { return Convert.ToDouble(value); } catch { return 0; }
    }

    public void Dispose() { }
}
