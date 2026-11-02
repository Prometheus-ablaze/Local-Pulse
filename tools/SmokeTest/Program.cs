using LocalPulse.Core.Collection;
using LocalPulse.Core.Telemetry;

// Live smoke test: exercise the real collectors against this machine and print
// a few samples so we can confirm readings and availability statuses are sane.
// Writes directly to a log file (with flush) so buffering can't hide the tail.

var logPath = args.Length > 0 ? args[0] : "smoke-direct.log";
using var log = new StreamWriter(logPath, append: false) { AutoFlush = true };
void W(string s) { log.WriteLine(s); Console.WriteLine(s); }

W("== SystemCollector (CPU/RAM) ==");
using (var sys = new SystemCollector(TimeSpan.FromSeconds(1)))
{
    for (int i = 0; i < 3; i++)
    {
        var s = sys.Sample(DateTimeOffset.Now);
        W($"[{i}] cpu={Fmt(s.Cpu)}  mem%={Fmt(s.MemoryPercent)}  "
            + $"free={Bytes(s.FreeMemory)}  total={Bytes(s.TotalMemory)}  "
            + $"commit={Bytes(s.CommittedBytes)}/{Bytes(s.CommitLimit)}  faults/s={Fmt(s.HardFaultsPerSec)}");
        Thread.Sleep(1000);
    }
}

W("");
W("== DetailCollector: hardware ==");
using var detail = new DetailCollector();
W("calling Collect #1 (prime) ...");
var first = detail.Collect(DateTimeOffset.Now, TimeSpan.FromSeconds(10));
W($"  hardware cpu={first.Hardware.Cpu}");
W($"  gpus={string.Join(", ", first.Hardware.Gpus)}");
W($"  drives={first.Drives.Count}  gpuBusy={Fmt(first.Gpu)}  procs={first.Processes.Count}");
W($"  issues={(first.Issues.Count == 0 ? "(none)" : string.Join(" | ", first.Issues))}");

Thread.Sleep(1200);
W("calling Collect #2 ...");
var snap = detail.Collect(DateTimeOffset.Now, TimeSpan.FromSeconds(10));
W($"GPU busy: {Fmt(snap.Gpu)}");
foreach (var d in snap.Drives)
    W($"  {d.Name} free={d.Free / 1073741824.0:0.0} GiB / {d.Total / 1073741824.0:0.0} GiB");
W($"Processes: {snap.Processes.Count}");
foreach (var p in snap.Processes.OrderByDescending(p => p.WorkingSet.Value ?? 0).Take(5))
    W($"  {p.Name} (pid {p.Pid}) ws={Bytes(p.WorkingSet)} priv={Bytes(p.PrivateBytes)} cpu={Fmt(p.Cpu)}");
W("DONE");

static string Fmt(Metric m) => m.Status switch
{
    Availability.Valid => $"{m.Value:0.0}{(m.Unit == "percent" ? "%" : "")}",
    _ => $"[{m.Status}]",
};

static string Bytes(Metric m) => m.Status == Availability.Valid && m.Value is { } v
    ? $"{v / 1073741824.0:0.00} GiB"
    : $"[{m.Status}]";
