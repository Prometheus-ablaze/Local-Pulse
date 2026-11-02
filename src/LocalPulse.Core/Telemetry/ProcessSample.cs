namespace LocalPulse.Core.Telemetry;

/// <summary>
/// A per-process reading. Identity is <see cref="Pid"/> + <see cref="StartTime"/>
/// (plan 2.3) so a recycled PID is never mistaken for the original process.
///
/// Memory is reported as several distinct measures on purpose: working set
/// includes shared pages and must not be summed as reclaimable RAM (plan 4.2).
/// </summary>
public sealed record ProcessSample
{
    public required int Pid { get; init; }

    /// <summary>Process start time; part of the stable identity key.</summary>
    public DateTimeOffset? StartTime { get; init; }

    /// <summary>Short process name (e.g. "chrome").</summary>
    public required string Name { get; init; }

    /// <summary>Full image path when accessible, else null.</summary>
    public string? ExecutablePath { get; init; }

    /// <summary>Working set in bytes (shared + private). Not uniquely reclaimable.</summary>
    public Metric WorkingSet { get; init; } = Metric.Unavailable("bytes", "n/a", DateTimeOffset.MinValue, TimeSpan.Zero);

    /// <summary>Private (committed) bytes. Closer to per-process cost than working set.</summary>
    public Metric PrivateBytes { get; init; } = Metric.Unavailable("bytes", "n/a", DateTimeOffset.MinValue, TimeSpan.Zero);

    /// <summary>CPU percent of the whole machine over the last interval. WarmingUp until two samples exist.</summary>
    public Metric Cpu { get; init; } = Metric.WarmingUp("percent", "n/a", DateTimeOffset.MinValue, TimeSpan.Zero);

    /// <summary>Stable identity key: "pid:startTicks". Falls back to pid when start time is inaccessible.</summary>
    public string IdentityKey => StartTime is { } s
        ? $"{Pid}:{s.UtcTicks}"
        : $"{Pid}:unknown";
}
