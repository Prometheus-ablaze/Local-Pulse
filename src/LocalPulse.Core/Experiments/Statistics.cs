namespace LocalPulse.Core.Experiments;

/// <summary>SKELETON — owned by the experiments workstream.</summary>
public static class Statistics
{
    public static MannWhitneyResult MannWhitneyU(IReadOnlyList<double> a, IReadOnlyList<double> b) => throw new NotImplementedException("skeleton: owned by workstream");
    public static (double Lower, double Upper) BootstrapMeanDiffCi(IReadOnlyList<double> baseline, IReadOnlyList<double> after, int iterations = 2000, double confidence = 0.95, int seed = 0) => throw new NotImplementedException("skeleton: owned by workstream");
    public static double CliffsDelta(IReadOnlyList<double> a, IReadOnlyList<double> b) => throw new NotImplementedException("skeleton: owned by workstream");
}
