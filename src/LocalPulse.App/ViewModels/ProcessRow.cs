using LocalPulse.Core.Analytics;
using LocalPulse.Core.Telemetry;

namespace LocalPulse.App.ViewModels;

/// <summary>
/// A row in the process table: either one process or, in "group by app" mode, all
/// instances of one executable added together. Mutable so live updates refresh values
/// in place without rebuilding the collection, which preserves selection, scroll
/// position and the user's column sort.
///
/// Each numeric column has a *Sort property where a missing reading sorts last.
/// </summary>
public sealed class ProcessRow : ObservableBase
{
    public string Key { get; }

    private string _name = "";
    public string Name { get => _name; private set => Set(ref _name, value); }

    private string _idDisplay = "";
    /// <summary>The PID, or the instance count when grouped.</summary>
    public string IdDisplay { get => _idDisplay; private set => Set(ref _idDisplay, value); }

    private double _idSort;
    public double IdSort { get => _idSort; private set => Set(ref _idSort, value); }

    private double? _cpu;
    private double _cpuSort = -1;
    public double CpuSort { get => _cpuSort; private set => Set(ref _cpuSort, value); }

    private string _cpuDisplay = "";
    public string CpuDisplay { get => _cpuDisplay; private set => Set(ref _cpuDisplay, value); }

    private double _cpuFraction;
    public double CpuFraction { get => _cpuFraction; private set => Set(ref _cpuFraction, value); }

    private double? _private;
    private double _privateSort = -1;
    public double PrivateSort { get => _privateSort; private set => Set(ref _privateSort, value); }

    private string _privateDisplay = "";
    public string PrivateDisplay { get => _privateDisplay; private set => Set(ref _privateDisplay, value); }

    private double _privateFraction;
    public double PrivateFraction { get => _privateFraction; private set => Set(ref _privateFraction, value); }

    private double _workingSetSort = -1;
    public double WorkingSetSort { get => _workingSetSort; private set => Set(ref _workingSetSort, value); }

    private string _workingSetDisplay = "";
    public string WorkingSetDisplay { get => _workingSetDisplay; private set => Set(ref _workingSetDisplay, value); }

    private string _tooltip = "";
    public string Tooltip { get => _tooltip; private set { if (Set(ref _tooltip, value)) Raise(nameof(FullTooltip)); } }

    private bool _isSelf;
    /// <summary>This row is Local Pulse itself. It stays visible but is left out of rankings.</summary>
    public bool IsSelf
    {
        get => _isSelf;
        set { if (Set(ref _isSelf, value)) Raise(nameof(FullTooltip)); }
    }

    /// <summary>Path tooltip, plus a note on the monitor's own row.</summary>
    public string FullTooltip => IsSelf
        ? Tooltip + "\nThis is Local Pulse itself. It isn't counted in the busiest or largest app rankings."
        : Tooltip;

    public double? Cpu => _cpu;
    public double? Private => _private;

    public ProcessRow(string key) => Key = key;

    public void UpdateFrom(ProcessSample s)
    {
        Name = s.Name;
        IdDisplay = s.Pid.ToString();
        IdSort = s.Pid;
        SetCpu(s.Cpu.IsUsable ? s.Cpu.Value : null, s.Cpu.Status);
        SetPrivate(s.PrivateBytes.IsUsable ? s.PrivateBytes.Value : null, s.PrivateBytes.Status);
        SetWorkingSet(s.WorkingSet.IsUsable ? s.WorkingSet.Value : null);
        Tooltip = s.ExecutablePath ?? "Path not accessible without administrator rights";
    }

    public void UpdateFrom(ProcessGroup g)
    {
        Name = g.Name;
        IdDisplay = g.Instances == 1 ? "1" : g.Instances.ToString();
        IdSort = g.Instances;
        SetCpu(g.CpuPercent, g.CpuPercent is null ? Availability.WarmingUp : Availability.Valid);
        SetPrivate(g.PrivateBytes, g.PrivateBytes is null ? Availability.AccessDenied : Availability.Valid);
        SetWorkingSet(g.WorkingSetBytes);
        Tooltip = (g.ExecutablePath ?? "Path not accessible without administrator rights") +
                  (g.Instances > 1 ? $"\n{g.Instances} instances added together" : "");
    }

    /// <summary>Scale the inline bars against the largest value in the current list.</summary>
    public void SetScale(double maxCpu, double maxPrivate)
    {
        CpuFraction = _cpu is { } c && maxCpu > 0 ? Math.Clamp(c / maxCpu, 0, 1) : 0;
        PrivateFraction = _private is { } p && maxPrivate > 0 ? Math.Clamp(p / maxPrivate, 0, 1) : 0;
    }

    private void SetCpu(double? v, Availability status)
    {
        _cpu = v;
        CpuSort = v ?? -1;
        CpuDisplay = v is { } c ? $"{c:0.0}%" : status == Availability.WarmingUp ? "Warming up" : Format.Missing;
    }

    private void SetPrivate(double? v, Availability status)
    {
        _private = v;
        PrivateSort = v ?? -1;
        PrivateDisplay = v is { } p ? Format.Bytes(p) : status == Availability.AccessDenied ? "No access" : Format.Missing;
    }

    private void SetWorkingSet(double? v)
    {
        WorkingSetSort = v ?? -1;
        WorkingSetDisplay = Format.Bytes(v);
    }
}
