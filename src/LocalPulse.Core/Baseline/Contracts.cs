namespace LocalPulse.Core.Baseline;

// CONTRACT FILE — shared by all workstreams. Change signatures only by agreement.

/// <summary>One hour of summarised readings. Stored locally only when the user opts in.</summary>
public sealed record HourlyAggregate(
    DateTimeOffset HourStart,
    int Samples,
    double CpuMean,
    double CpuP95,
    double MemoryMean,
    double MemoryP95);

/// <summary>Shewhart control limits computed from the machine's own baseline.</summary>
public sealed record ControlLimits(double Mean, double Sigma, double Lower, double Upper, int Samples);

/// <summary>7 x 24 grid (day of week x hour) of p95 values; null where there is no data.</summary>
public sealed record HeatmapModel(double?[,] Cells, string Metric);
