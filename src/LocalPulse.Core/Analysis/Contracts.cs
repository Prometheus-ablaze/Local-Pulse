using LocalPulse.Core.Telemetry;

namespace LocalPulse.Core.Analysis;

// CONTRACT FILE — shared by all workstreams. Change signatures only by agreement.

/// <summary>Which resource is the binding constraint right now (Theory of Constraints framing).</summary>
public enum BottleneckState
{
    InsufficientEvidence,
    Idle,
    CpuBound,
    MemoryPressured,
    DiskBound,
    Mixed,
}

/// <summary>A classifier verdict with the evidence that produced it.</summary>
public sealed record BottleneckVerdict(
    BottleneckState State,
    string Headline,
    IReadOnlyList<string> Evidence,
    DateTimeOffset Since);
