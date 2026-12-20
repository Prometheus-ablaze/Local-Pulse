namespace LocalPulse.App.ViewModels;

/// <summary>One row of the "This session" receipts table (display strings only).</summary>
public sealed record ReceiptRow(string App, string CpuMinutes, string PeakPrivate, string AverageCpu);

/// <summary>One row of the grouped-by-app process table.</summary>
public sealed record AppRow(string Name, int Count, string MemoryDisplay, string PrivateDisplay, string CpuDisplay);

/// <summary>One comparison row of a finished before/after experiment.</summary>
public sealed record ExperimentRow(string Metric, string Baseline, string After, string Difference, string Outcome);
