namespace LocalPulse.App.ViewModels;

/// <summary>One CPU spike: when, how high, and which apps were using the CPU then.</summary>
public sealed record SpikeRow(string Time, string Cpu, string Who);

/// <summary>One row of the "since Local Pulse started" table (display strings only).</summary>
public sealed record ReceiptRow(string App, string CpuTime, string PeakPrivate, string AverageCpu);

/// <summary>One comparison row of a finished before/after test.</summary>
public sealed record ExperimentRow(string Metric, string Baseline, string After, string Difference, string Outcome);
