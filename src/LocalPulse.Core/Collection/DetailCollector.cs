using System.Management;
using System.Text.RegularExpressions;
using LocalPulse.Core.Telemetry;

namespace LocalPulse.Core.Collection;

/// <summary>
/// Collects slow-cadence "Windows details": fixed drives, busiest GPU engine, and
/// (once) static hardware names. Faithful port of collector.ps1's CIM queries.
///
/// Every WMI/CIM query is run on a worker task with a bounded timeout (plan 2.4).
/// WMI calls can stall under COM/apartment pressure; a stalled query is abandoned,
/// recorded as an issue, and never blocks the monitor. Hardware names are cached on
/// first success. GPU busy% is computed as the original did: group engine instances
/// by engine type (stripping "pid_N_"), sum utilization per group, take the peak.
/// </summary>
public sealed class DetailCollector : IDisposable
{
    private static readonly TimeSpan QueryTimeout = TimeSpan.FromSeconds(6);

    private readonly ProcessCollector _processes = new();
    private HardwareInfo? _hardware;
    private readonly List<string> _staticIssues = new();
    private static readonly Regex EnginePidPrefix = new(@"^pid_\d+_", RegexOptions.Compiled);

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
    /// Run a CIM query on a worker thread, projecting each row with <paramref name="project"/>,
    /// and give up after <see cref="QueryTimeout"/>. Returns null on timeout or failure so
    /// callers can record an availability issue rather than block.
    /// </summary>
    private static List<T>? RunQuery<T>(string query, Func<ManagementBaseObject, T?> project) where T : class
    {
        try
        {
            var task = Task.Run(() =>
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

            return task.Wait(QueryTimeout) ? task.Result : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Same as <see cref="RunQuery{T}"/> but projects value types (e.g. doubles).</summary>
    private static List<T>? RunQueryStruct<T>(string query, Func<ManagementBaseObject, T> project) where T : struct
    {
        try
        {
            var task = Task.Run(() =>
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

            return task.Wait(QueryTimeout) ? task.Result : null;
        }
        catch
        {
            return null;
        }
    }

    private HardwareInfo EnsureHardware(List<string> issues)
    {
        if (_hardware is not null)
        {
            issues.AddRange(_staticIssues);
            return _hardware;
        }

        var cpuRows = RunQuery("SELECT Name FROM Win32_Processor",
            mo => mo["Name"]?.ToString()?.Trim());
        string? cpu = cpuRows?.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s));
        if (cpuRows is null) _staticIssues.Add("CPU model unavailable");

        var gpuRows = RunQuery("SELECT Name FROM Win32_VideoController",
            mo => mo["Name"]?.ToString()?.Trim());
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
            mo =>
            {
                var rawName = mo["Name"]?.ToString() ?? string.Empty;
                var engine = EnginePidPrefix.Replace(rawName, string.Empty);
                return (engine, util: ToDouble(mo["UtilizationPercentage"]));
            });

        if (rows is null)
        {
            issues.Add("GPU activity counter unavailable");
            return Metric.Unavailable("percent", "GPUEngine counter", now, interval);
        }
        if (rows.Count == 0)
        {
            issues.Add("GPU activity counter unavailable");
            return Metric.Unavailable("percent", "GPUEngine counter", now, interval);
        }

        var groups = new Dictionary<string, double>();
        foreach (var (engine, util) in rows)
            groups[engine] = groups.TryGetValue(engine, out var acc) ? acc + util : util;

        double peak = groups.Count > 0 ? groups.Values.Max() : 0;
        return Metric.Valid(Math.Clamp(peak, 0, 100), "percent", "GPUEngine counter", now, interval);
    }

    private static double ToDouble(object? value)
    {
        if (value is null) return 0;
        try { return Convert.ToDouble(value); } catch { return 0; }
    }

    public void Dispose() { }
}
