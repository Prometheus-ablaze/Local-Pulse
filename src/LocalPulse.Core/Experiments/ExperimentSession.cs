using LocalPulse.Core.Telemetry;

namespace LocalPulse.Core.Experiments;

/// <summary>SKELETON — owned by the experiments workstream.</summary>
public sealed class ExperimentSession
{
    public ExperimentPhase Phase => throw new NotImplementedException("skeleton: owned by workstream");
    public void StartBaseline(DateTimeOffset now) => throw new NotImplementedException("skeleton: owned by workstream");
    public void MarkChange(DateTimeOffset now) => throw new NotImplementedException("skeleton: owned by workstream");
    public void StartAfter(DateTimeOffset now) => throw new NotImplementedException("skeleton: owned by workstream");
    public void Add(SystemSample sample) => throw new NotImplementedException("skeleton: owned by workstream");
    public ExperimentReport Finish(DateTimeOffset now) => throw new NotImplementedException("skeleton: owned by workstream");
}
