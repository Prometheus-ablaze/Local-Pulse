namespace LocalPulse.Core.Experiments;

// CONTRACT FILE — shared by all workstreams. Change signatures only by agreement.

public enum ExperimentPhase { NotStarted, Baseline, Change, After, Complete }

/// <summary>Conservative result labels — never claims a speed-up.</summary>
public enum ExperimentOutcome { DetectableChange, NoDetectableChange, TooNoisyToTell }

public sealed record MannWhitneyResult(double U, double Z, double PValue);

public sealed record MetricComparison(
    string Metric,
    string Unit,
    double BaselineMean,
    double AfterMean,
    double MeanDifference,
    double CiLower,
    double CiUpper,
    double PValue,
    double CliffsDelta,
    ExperimentOutcome Outcome);

public sealed record ExperimentReport(
    DateTimeOffset BaselineStart,
    DateTimeOffset AfterEnd,
    int BaselineSamples,
    int AfterSamples,
    IReadOnlyList<MetricComparison> Comparisons,
    string Summary);
