using LocalPulse.Core.Telemetry;

namespace LocalPulse.App.ViewModels;

/// <summary>
/// A row in the process table. Mutable so live updates refresh values in place
/// without rebuilding the collection — preserving selection and sort (plan 4.6).
/// Keyed by the process identity (PID + start time).
/// </summary>
public sealed class ProcessRow : ObservableBase
{
    public string IdentityKey { get; }

    private string _name = "";
    public string Name { get => _name; set => Set(ref _name, value); }

    private int _pid;
    public int Pid { get => _pid; set => Set(ref _pid, value); }

    private double _workingSetBytes;
    public double WorkingSetBytes { get => _workingSetBytes; set { if (Set(ref _workingSetBytes, value)) Raise(nameof(MemoryDisplay)); } }

    private double? _cpuPercent;
    public double? CpuPercent { get => _cpuPercent; set { if (Set(ref _cpuPercent, value)) Raise(nameof(CpuDisplay)); } }

    private string _cpuStatus = "";
    public string CpuStatus { get => _cpuStatus; set { if (Set(ref _cpuStatus, value)) Raise(nameof(CpuDisplay)); } }

    public string MemoryDisplay => $"{WorkingSetBytes / 1048576.0:0} MiB";

    public string CpuDisplay => CpuPercent is { } c ? $"{c:0.0}%" : "Warming up";

    public ProcessRow(string identityKey) => IdentityKey = identityKey;

    public void UpdateFrom(ProcessSample s)
    {
        Name = s.Name;
        Pid = s.Pid;
        if (s.WorkingSet.IsUsable) WorkingSetBytes = s.WorkingSet.Value!.Value;
        if (s.Cpu.Status == Availability.Valid) { CpuPercent = s.Cpu.Value; CpuStatus = "valid"; }
        else { CpuPercent = null; CpuStatus = s.Cpu.Status.ToString(); }
    }
}
