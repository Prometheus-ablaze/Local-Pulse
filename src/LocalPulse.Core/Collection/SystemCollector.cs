using System.Diagnostics;
using LocalPulse.Core.Telemetry;

namespace LocalPulse.Core.Collection;

/// <summary>
/// Collects the fast-cadence system sample: CPU utilization, physical memory,
/// commit totals and hard page faults. Replaces the Node os.cpus()/freemem path
/// with Windows performance counters and native memory queries.
///
/// Counters need one interval to produce a first delta, so the very first sample
/// reports CPU and paging as <see cref="Availability.WarmingUp"/> rather than 0
/// (plan 2.1). The collector is resilient: if a counter cannot be created or read,
/// that single metric is marked unavailable/access-denied and the rest still flow.
/// </summary>
public sealed class SystemCollector : IDisposable
{
    private readonly TimeSpan _interval;
    private PerformanceCounter? _cpu;
    private PerformanceCounter? _pageReads;     // Memory\Page Reads/sec = hard faults that hit disk
    private bool _cpuWarm;
    private bool _pageWarm;
    private string _cpuSource = "Processor(_Total)\\% Processor Time";
    private string _pageSource = "Memory\\Page Reads/sec";

    // Queue / disk counters (T5). Processor Queue Length is an instantaneous
    // count and needs no warm-up; the PhysicalDisk counters are computed from
    // two raw samples, so their first read is reported as WarmingUp.
    private readonly CounterSlot _procQueue = new("System", "Processor Queue Length", null, "threads", needsWarmup: false);
    private readonly CounterSlot _diskTime = new("PhysicalDisk", "% Disk Time", "_Total", "percent", needsWarmup: true, min: 0, max: 100);
    private readonly CounterSlot _diskQueue = new("PhysicalDisk", "Avg. Disk Queue Length", "_Total", "requests", needsWarmup: true, min: 0);
    private readonly CounterSlot _diskTransfers = new("PhysicalDisk", "Disk Transfers/sec", "_Total", "transfers/s", needsWarmup: true, min: 0);

    public SystemCollector(TimeSpan interval)
    {
        _interval = interval;
        TryInitCounters();
    }

    private void TryInitCounters()
    {
        try
        {
            _cpu = new PerformanceCounter("Processor", "% Processor Time", "_Total", readOnly: true);
            _ = _cpu.NextValue(); // prime; first read is a baseline
        }
        catch (UnauthorizedAccessException) { _cpu = null; _cpuSource = "access denied"; }
        catch (Exception) { _cpu = null; _cpuSource = "unavailable"; }

        try
        {
            _pageReads = new PerformanceCounter("Memory", "Page Reads/sec", readOnly: true);
            _ = _pageReads.NextValue();
        }
        catch (UnauthorizedAccessException) { _pageReads = null; _pageSource = "access denied"; }
        catch (Exception) { _pageReads = null; _pageSource = "unavailable"; }

        _procQueue.Init();
        _diskTime.Init();
        _diskQueue.Init();
        _diskTransfers.Init();
    }

    /// <summary>Take one structured system sample at <paramref name="now"/>.</summary>
    public SystemSample Sample(DateTimeOffset now)
    {
        var cpu = ReadCpu(now);
        var paging = ReadPaging(now);
        var (memPercent, total, free, committed, limit) = ReadMemory(now);

        return new SystemSample
        {
            Time = now,
            Cpu = cpu,
            MemoryPercent = memPercent,
            TotalMemory = total,
            FreeMemory = free,
            CommittedBytes = committed,
            CommitLimit = limit,
            HardFaultsPerSec = paging,
            ProcessorQueueLength = _procQueue.Read(now, _interval),
            DiskTimePercent = _diskTime.Read(now, _interval),
            DiskQueueLength = _diskQueue.Read(now, _interval),
            DiskTransfersPerSec = _diskTransfers.Read(now, _interval),
        };
    }

    private Metric ReadCpu(DateTimeOffset now)
    {
        if (_cpu is null)
            return _cpuSource.Contains("denied")
                ? Metric.AccessDenied("percent", _cpuSource, now, _interval)
                : Metric.Unavailable("percent", _cpuSource, now, _interval);
        try
        {
            var v = _cpu.NextValue();
            if (!_cpuWarm) { _cpuWarm = true; return Metric.WarmingUp("percent", _cpuSource, now, _interval); }
            return Metric.Valid(Math.Clamp(v, 0, 100), "percent", _cpuSource, now, _interval);
        }
        catch (UnauthorizedAccessException) { return Metric.AccessDenied("percent", _cpuSource, now, _interval); }
        catch (Exception) { return Metric.Unavailable("percent", _cpuSource, now, _interval); }
    }

    private Metric ReadPaging(DateTimeOffset now)
    {
        if (_pageReads is null)
            return _pageSource.Contains("denied")
                ? Metric.AccessDenied("faults/s", _pageSource, now, _interval)
                : Metric.Unavailable("faults/s", _pageSource, now, _interval);
        try
        {
            var v = _pageReads.NextValue();
            if (!_pageWarm) { _pageWarm = true; return Metric.WarmingUp("faults/s", _pageSource, now, _interval); }
            return Metric.Valid(Math.Max(0, v), "faults/s", _pageSource, now, _interval);
        }
        catch (UnauthorizedAccessException) { return Metric.AccessDenied("faults/s", _pageSource, now, _interval); }
        catch (Exception) { return Metric.Unavailable("faults/s", _pageSource, now, _interval); }
    }

    private (Metric percent, Metric total, Metric free, Metric committed, Metric limit) ReadMemory(DateTimeOffset now)
    {
        var phys = NativeMemory.QueryPhysical();
        var commit = NativeMemory.QueryCommit();

        Metric percent, total, free;
        if (phys is { } p && p.TotalBytes > 0)
        {
            double usedPct = 100.0 * (1.0 - (double)p.AvailableBytes / p.TotalBytes);
            percent = Metric.Valid(Math.Clamp(usedPct, 0, 100), "percent", "GlobalMemoryStatusEx", now, _interval);
            total = Metric.Valid(p.TotalBytes, "bytes", "GlobalMemoryStatusEx", now, _interval);
            free = Metric.Valid(p.AvailableBytes, "bytes", "GlobalMemoryStatusEx", now, _interval);
        }
        else
        {
            percent = Metric.Unavailable("percent", "GlobalMemoryStatusEx", now, _interval);
            total = Metric.Unavailable("bytes", "GlobalMemoryStatusEx", now, _interval);
            free = Metric.Unavailable("bytes", "GlobalMemoryStatusEx", now, _interval);
        }

        Metric committed, limit;
        if (commit is { } c && c.CommitLimitBytes > 0)
        {
            committed = Metric.Valid(c.CommitTotalBytes, "bytes", "GetPerformanceInfo", now, _interval);
            limit = Metric.Valid(c.CommitLimitBytes, "bytes", "GetPerformanceInfo", now, _interval);
        }
        else
        {
            committed = Metric.Unavailable("bytes", "GetPerformanceInfo", now, _interval);
            limit = Metric.Unavailable("bytes", "GetPerformanceInfo", now, _interval);
        }

        return (percent, total, free, committed, limit);
    }

    public void Dispose()
    {
        _cpu?.Dispose();
        _pageReads?.Dispose();
        _procQueue.Dispose();
        _diskTime.Dispose();
        _diskQueue.Dispose();
        _diskTransfers.Dispose();
    }

    /// <summary>
    /// One performance counter following the same pattern as CPU/paging above:
    /// created in try/catch, optional warm-up on the first read, and an
    /// AccessDenied/Unavailable metric (never 0) when it cannot be read.
    /// </summary>
    private sealed class CounterSlot : IDisposable
    {
        private readonly string _category, _counter, _unit;
        private readonly string? _instance;
        private readonly bool _needsWarmup;
        private readonly double _min, _max;
        private PerformanceCounter? _pc;
        private bool _warm;
        private string _source;

        public CounterSlot(string category, string counter, string? instance, string unit, bool needsWarmup,
            double min = double.NegativeInfinity, double max = double.PositiveInfinity)
        {
            _category = category; _counter = counter; _instance = instance; _unit = unit;
            _needsWarmup = needsWarmup; _min = min; _max = max;
            _source = instance is null ? $"{category}\\{counter}" : $"{category}({instance})\\{counter}";
        }

        public void Init()
        {
            try
            {
                _pc = _instance is null
                    ? new PerformanceCounter(_category, _counter, readOnly: true)
                    : new PerformanceCounter(_category, _counter, _instance, readOnly: true);
                _ = _pc.NextValue(); // prime; first read is a baseline for computed counters
            }
            catch (UnauthorizedAccessException) { _pc = null; _source = "access denied"; }
            catch (Exception) { _pc = null; _source = "unavailable"; }
        }

        public Metric Read(DateTimeOffset now, TimeSpan interval)
        {
            if (_pc is null)
                return _source.Contains("denied")
                    ? Metric.AccessDenied(_unit, _source, now, interval)
                    : Metric.Unavailable(_unit, _source, now, interval);
            try
            {
                var v = _pc.NextValue();
                if (_needsWarmup && !_warm) { _warm = true; return Metric.WarmingUp(_unit, _source, now, interval); }
                return Metric.Valid(Math.Clamp(v, _min, _max), _unit, _source, now, interval);
            }
            catch (UnauthorizedAccessException) { return Metric.AccessDenied(_unit, _source, now, interval); }
            catch (Exception) { return Metric.Unavailable(_unit, _source, now, interval); }
        }

        public void Dispose() => _pc?.Dispose();
    }
}
