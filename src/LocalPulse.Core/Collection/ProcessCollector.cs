using System.Diagnostics;
using LocalPulse.Core.Telemetry;

namespace LocalPulse.Core.Collection;

/// <summary>
/// Collects per-process readings on the slow cadence. Faithful port of the
/// collector.ps1 loop: identity is PID + start time, CPU is a delta of total
/// processor time normalized to logical-processor count and the elapsed interval,
/// clamped to 0..100. A process needs two samples before CPU is meaningful, so the
/// first time it is seen CPU is <see cref="Availability.WarmingUp"/> (plan 2.3).
///
/// Inaccessible processes are skipped silently (Access Denied on protected system
/// processes is expected without elevation), matching the original behavior.
/// </summary>
public sealed class ProcessCollector
{
    private readonly int _logicalProcessors;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _lastElapsedSeconds;
    // identity key -> cumulative processor seconds at last sample
    private Dictionary<string, double> _previous = new();
    // identity key -> executable path. A process's image never changes, so it is read once.
    private Dictionary<string, string?> _paths = new();

    public ProcessCollector()
    {
        _logicalProcessors = Math.Max(1, Environment.ProcessorCount);
        _lastElapsedSeconds = _clock.Elapsed.TotalSeconds;
    }

    /// <summary>
    /// Snapshot all accessible processes. Returns the readings plus any issue strings
    /// (e.g. when the whole enumeration fails).
    /// </summary>
    public (IReadOnlyList<ProcessSample> processes, IReadOnlyList<string> issues) Collect(DateTimeOffset now, TimeSpan interval)
    {
        var issues = new List<string>();
        var results = new List<ProcessSample>();
        var current = new Dictionary<string, double>();
        var paths = new Dictionary<string, string?>();

        double nowSeconds = _clock.Elapsed.TotalSeconds;
        double elapsed = Math.Max(0.1, nowSeconds - _lastElapsedSeconds);

        Process[] processes;
        try
        {
            processes = Process.GetProcesses();
        }
        catch
        {
            issues.Add("Process list unavailable");
            return (results, issues);
        }

        foreach (var proc in processes)
        {
            try
            {
                DateTimeOffset? startTime = null;
                try { startTime = proc.StartTime; } catch { /* access denied; identity falls back to pid */ }

                string key = startTime is { } st ? $"{proc.Id}:{st.Ticks}" : $"{proc.Id}:unknown";

                double cpuSeconds;
                try { cpuSeconds = proc.TotalProcessorTime.TotalSeconds; }
                catch { continue; } // can't read CPU time -> skip this process entirely, as the PS version did

                Metric cpu;
                if (_previous.TryGetValue(key, out var prevSeconds))
                {
                    double pct = 100.0 * (cpuSeconds - prevSeconds) / elapsed / _logicalProcessors;
                    cpu = Metric.Valid(Math.Round(Math.Clamp(pct, 0, 100), 1), "percent", "Process.TotalProcessorTime", now, interval);
                }
                else
                {
                    cpu = Metric.WarmingUp("percent", "Process.TotalProcessorTime", now, interval);
                }
                current[key] = cpuSeconds;

                // Reading MainModule enumerates the target's modules, so do it once per process.
                if (!_paths.TryGetValue(key, out var path))
                {
                    try { path = proc.MainModule?.FileName; } catch { /* 32/64-bit or access mismatch */ }
                }
                paths[key] = path;

                results.Add(new ProcessSample
                {
                    Pid = proc.Id,
                    StartTime = startTime,
                    Name = proc.ProcessName,
                    ExecutablePath = path,
                    WorkingSet = Metric.Valid(proc.WorkingSet64, "bytes", "Process.WorkingSet64", now, interval),
                    PrivateBytes = SafePrivateBytes(proc, now, interval),
                    Cpu = cpu,
                });
            }
            catch
            {
                // Process may have exited mid-enumeration; ignore and continue (plan 2.4).
            }
            finally
            {
                proc.Dispose();
            }
        }

        _previous = current;
        _paths = paths; // drops entries for processes that have exited
        _lastElapsedSeconds = nowSeconds;
        return (results, issues);
    }

    private static Metric SafePrivateBytes(Process proc, DateTimeOffset now, TimeSpan interval)
    {
        try { return Metric.Valid(proc.PrivateMemorySize64, "bytes", "Process.PrivateMemorySize64", now, interval); }
        catch (UnauthorizedAccessException) { return Metric.AccessDenied("bytes", "Process.PrivateMemorySize64", now, interval); }
        catch { return Metric.Unavailable("bytes", "Process.PrivateMemorySize64", now, interval); }
    }
}
