using LocalPulse.Core.Telemetry;

namespace LocalPulse.Core.Replay;

/// <summary>SKELETON — owned by the baseline workstream. Deterministic fake telemetry for tests.</summary>
public static class SyntheticTelemetry
{
    public static IReadOnlyList<SystemSample> Generate(DateTimeOffset start, TimeSpan step, int count, Func<int, double> cpu, Func<int, double> memory, int seed = 0) => throw new NotImplementedException("skeleton: owned by workstream");
}
