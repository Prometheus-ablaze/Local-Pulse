using LocalPulse.Core.Telemetry;

namespace LocalPulse.Core.Replay;

/// <summary>
/// Deterministic fake telemetry for tests and replay. Values come from the supplied
/// functions; when <c>seed</c> is non-zero a small reproducible jitter (±0.5 points)
/// is added so tests can exercise noisy-but-repeatable data.
/// </summary>
public static class SyntheticTelemetry
{
    public const string Source = "synthetic";
    public const double TotalMemoryBytes = 16d * 1024 * 1024 * 1024;

    public static IReadOnlyList<SystemSample> Generate(DateTimeOffset start, TimeSpan step, int count, Func<int, double> cpu, Func<int, double> memory, int seed = 0)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(memory);
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));

        var rng = seed != 0 ? new Random(seed) : null;
        var list = new List<SystemSample>(count);
        for (int i = 0; i < count; i++)
        {
            var t = start + TimeSpan.FromTicks(step.Ticks * i);
            double c = Clamp(cpu(i) + Jitter(rng));
            double m = Clamp(memory(i) + Jitter(rng));
            double free = TotalMemoryBytes * (1 - m / 100.0);
            list.Add(new SystemSample
            {
                Time = t,
                Cpu = Metric.Valid(c, "percent", Source, t, step),
                MemoryPercent = Metric.Valid(m, "percent", Source, t, step),
                TotalMemory = Metric.Valid(TotalMemoryBytes, "bytes", Source, t, step),
                FreeMemory = Metric.Valid(free, "bytes", Source, t, step),
            });
        }
        return list;
    }

    /// <summary>Return a copy whose Cpu is <see cref="Metric.Unavailable"/> for indices fromIndex..toIndex (inclusive).</summary>
    public static IReadOnlyList<SystemSample> WithGap(IReadOnlyList<SystemSample> samples, int fromIndex, int toIndex)
    {
        ArgumentNullException.ThrowIfNull(samples);
        var list = new List<SystemSample>(samples.Count);
        for (int i = 0; i < samples.Count; i++)
        {
            var s = samples[i];
            list.Add(i >= fromIndex && i <= toIndex
                ? s with { Cpu = Metric.Unavailable("percent", Source, s.Time, s.Cpu.Interval) }
                : s);
        }
        return list;
    }

    private static double Jitter(Random? rng) => rng is null ? 0 : rng.NextDouble() - 0.5;
    private static double Clamp(double v) => double.IsNaN(v) ? 0 : Math.Clamp(v, 0, 100);
}
