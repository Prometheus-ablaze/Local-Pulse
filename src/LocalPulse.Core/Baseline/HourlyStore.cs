using LocalPulse.Core.Telemetry;

namespace LocalPulse.Core.Baseline;

/// <summary>SKELETON — owned by the baseline workstream. Opt-in local store.</summary>
public sealed class HourlyStore
{
    public HourlyStore(string directory, int retentionDays = 30) { }
    public void Add(SystemSample sample) => throw new NotImplementedException("skeleton: owned by workstream");
    public IReadOnlyList<HourlyAggregate> Load() => throw new NotImplementedException("skeleton: owned by workstream");
    public void Save() => throw new NotImplementedException("skeleton: owned by workstream");
}
