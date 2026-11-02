namespace LocalPulse.Core.Telemetry;

/// <summary>
/// One point of live system history, taken on the fast (CPU/RAM) cadence.
/// Mirrors the original Node <c>history</c> entry but every field is a
/// structured <see cref="Metric"/> so unavailable readings stay honest.
///
/// Memory figures use bytes for the absolute measures and percent for
/// utilization, matching the browser dashboard's expectations.
/// </summary>
public sealed record SystemSample
{
    public required DateTimeOffset Time { get; init; }

    /// <summary>CPU utilization across all logical processors, percent (0..100).</summary>
    public required Metric Cpu { get; init; }

    /// <summary>Used physical memory as a percent of total (0..100).</summary>
    public required Metric MemoryPercent { get; init; }

    /// <summary>Total physical memory, bytes.</summary>
    public required Metric TotalMemory { get; init; }

    /// <summary>Available physical memory, bytes.</summary>
    public required Metric FreeMemory { get; init; }

    /// <summary>Committed bytes (plan 2.2): memory the system has promised.</summary>
    public Metric CommittedBytes { get; init; } = DefaultUnavailable("bytes", "n/a");

    /// <summary>Commit limit, bytes (physical RAM + pagefile).</summary>
    public Metric CommitLimit { get; init; } = DefaultUnavailable("bytes", "n/a");

    /// <summary>Hard page faults per second (plan 2.2, 3.2). Not all are pagefile swaps.</summary>
    public Metric HardFaultsPerSec { get; init; } = DefaultUnavailable("faults/s", "n/a");

    /// <summary>Busiest GPU engine activity, percent (0..100).</summary>
    public Metric Gpu { get; init; } = DefaultUnavailable("percent", "n/a");

    private static Metric DefaultUnavailable(string unit, string source)
        => Metric.Unavailable(unit, source, DateTimeOffset.MinValue, TimeSpan.Zero);
}
