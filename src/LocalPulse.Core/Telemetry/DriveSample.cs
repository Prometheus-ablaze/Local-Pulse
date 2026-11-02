namespace LocalPulse.Core.Telemetry;

/// <summary>
/// A fixed local disk reading. <see cref="Total"/> and <see cref="Free"/> are in bytes,
/// matching the original collector (Win32_LogicalDisk Size/FreeSpace).
/// </summary>
public sealed record DriveSample
{
    public required string Name { get; init; }
    public required double Total { get; init; }
    public required double Free { get; init; }
}

/// <summary>
/// The "Windows details" bundle collected on the slower cadence: drives, GPU,
/// processes and any per-counter availability issues. Mirrors the shape the
/// PowerShell collector produced, plus a capture timestamp used for staleness.
/// </summary>
public sealed record DetailSnapshot
{
    public required DateTimeOffset Time { get; init; }
    public IReadOnlyList<DriveSample> Drives { get; init; } = Array.Empty<DriveSample>();
    public IReadOnlyList<ProcessSample> Processes { get; init; } = Array.Empty<ProcessSample>();
    public Metric Gpu { get; init; } = Metric.Unavailable("percent", "n/a", DateTimeOffset.MinValue, TimeSpan.Zero);
    public IReadOnlyList<string> Issues { get; init; } = Array.Empty<string>();
    public HardwareInfo Hardware { get; init; } = new();
}

/// <summary>Static hardware identity, cached once (plan 2.4).</summary>
public sealed record HardwareInfo
{
    public string? Cpu { get; init; }
    public IReadOnlyList<string> Gpus { get; init; } = Array.Empty<string>();
}
