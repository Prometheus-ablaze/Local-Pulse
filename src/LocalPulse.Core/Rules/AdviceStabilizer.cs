using LocalPulse.Core.Telemetry;

namespace LocalPulse.Core.Rules;

/// <summary>SKELETON — owned by the foundation workstream. Hysteresis + cooldown so advice doesn't flicker.</summary>
public sealed class AdviceStabilizer
{
    public IReadOnlyList<Recommendation> Stabilize(IReadOnlyList<Recommendation> raw, IReadOnlyList<SystemSample> history, DateTimeOffset now) => throw new NotImplementedException("skeleton: owned by workstream");
}
