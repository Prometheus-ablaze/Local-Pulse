using LocalPulse.Core.Telemetry;

namespace LocalPulse.Core.Attribution;

// CONTRACT FILE — shared by all workstreams. Change signatures only by agreement.

/// <summary>Processes grouped by verified executable identity (e.g. all chrome.exe processes).</summary>
public sealed record AppGroup(
    string Key,
    string DisplayName,
    IReadOnlyList<ProcessSample> Members,
    double? CpuPercent,
    double? WorkingSetBytes,
    double? PrivateBytes);

/// <summary>Cumulative per-app cost for the session.</summary>
public sealed record AppReceipt(
    string Key,
    string DisplayName,
    double CpuSeconds,
    double PeakPrivateBytes,
    double AverageCpuPercent,
    DateTimeOffset FirstSeen,
    DateTimeOffset LastSeen);

public sealed record SpikeContributor(string App, double CpuPercent);

/// <summary>A CPU spike with the top contributors at that moment ("blame strip").</summary>
public sealed record SpikeMark(DateTimeOffset Time, double Cpu, IReadOnlyList<SpikeContributor> Top);
