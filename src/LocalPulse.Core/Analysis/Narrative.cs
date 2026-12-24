using LocalPulse.Core.Rules;

namespace LocalPulse.Core.Analysis;

/// <summary>How the headline should be read. Drives emphasis, never a diagnosis.</summary>
public enum VerdictTone
{
    /// <summary>No readings yet, or not enough to judge.</summary>
    Waiting,

    /// <summary>Nothing crossed the suggestion threshold in the window.</summary>
    Calm,

    /// <summary>A reading crossed the threshold but did not stay there.</summary>
    Spike,

    /// <summary>The rule engine produced at least one suggestion.</summary>
    Review,
}

/// <summary>A plain-language summary of the current window: one headline, one supporting sentence.</summary>
public sealed record Verdict(string Headline, string Detail, VerdictTone Tone, string ShortLabel);

/// <summary>Inputs for <see cref="Narrative.Summarize"/>. Everything is optional except the window.</summary>
public sealed record NarrativeInput
{
    public required double WindowSeconds { get; init; }
    public SeriesStats Cpu { get; init; } = SeriesStats.Empty;
    public SeriesStats Memory { get; init; } = SeriesStats.Empty;
    public IReadOnlyList<Recommendation> Advice { get; init; } = Array.Empty<Recommendation>();

    /// <summary>Busiest process by CPU (summed by name), if known.</summary>
    public (string Name, double Percent)? TopCpu { get; init; }

    /// <summary>Largest process by private bytes (summed by name), if known.</summary>
    public (string Name, double Bytes)? TopMemory { get; init; }

    /// <summary>The bottleneck classifier's verdict and its one-sentence summary, if available.</summary>
    public BottleneckVerdict? Bottleneck { get; init; }
    public string BottleneckSummary { get; init; } = "";

    /// <summary>Seconds of history collected so far, regardless of the selected window.</summary>
    public double ObservedSeconds { get; init; }
}

/// <summary>
/// Writes the dashboard headline from measured data. The wording follows the
/// product's rules: report what was measured, call high usage "load" rather than
/// a problem, and never promise that acting on it will make the PC faster.
/// </summary>
public static class Narrative
{
    public const double Threshold = 85.0;
    public const double MinObservationSeconds = 30.0;

    public static Verdict Summarize(NarrativeInput input)
    {
        var cpu = input.Cpu;
        var mem = input.Memory;
        string window = DescribeWindow(input.WindowSeconds);

        if (cpu.Count == 0 && mem.Count == 0)
        {
            return new Verdict(
                "Waiting for the first reading.",
                "Local Pulse reads CPU and memory every 3 seconds.",
                VerdictTone.Waiting, "Starting");
        }

        if (input.ObservedSeconds < MinObservationSeconds)
        {
            return new Verdict(
                "Building a baseline.",
                $"CPU is at {Pct(cpu.Current)} and memory at {Pct(mem.Current)} right now. " +
                "Suggestions need at least 30 seconds of readings.",
                VerdictTone.Waiting, "Baseline");
        }

        // A named bottleneck rests on two signals, so it outranks a single high reading.
        if (input.Bottleneck is { State: not (BottleneckState.Idle or BottleneckState.InsufficientEvidence) } b)
        {
            return new Verdict(b.Headline + ".",
                $"{input.BottleneckSummary} Over {window}, CPU averaged {Pct(cpu.Mean)} and memory {Pct(mem.Mean)}.".TrimStart(),
                VerdictTone.Review, "Review");
        }

        bool memAdvice = input.Advice.Any(a => a.Id == "memory");
        bool cpuAdvice = input.Advice.Any(a => a.Id == "cpu");
        var driveAdvice = input.Advice.Where(a => a.Id.StartsWith("drive-", StringComparison.Ordinal)).ToList();

        if (memAdvice && cpuAdvice)
        {
            return new Verdict(
                "CPU and memory are both under sustained load.",
                $"Over {window}, CPU averaged {Pct(cpu.Mean)} and memory {Pct(mem.Mean)}. " +
                $"{TopCpuClause(input)} The Advice tab lists steps you can try.",
                VerdictTone.Review, "Review");
        }

        if (memAdvice)
        {
            return new Verdict(
                $"Memory averaged {Pct(mem.Mean)} over {window}.",
                $"{TopMemoryClause(input)} The Advice tab lists steps you can try.",
                VerdictTone.Review, "Review");
        }

        if (cpuAdvice)
        {
            return new Verdict(
                $"The processor averaged {Pct(cpu.Mean)} over {window}.",
                $"{TopCpuClause(input)} If that work is expected, let it finish.",
                VerdictTone.Review, "Review");
        }

        if (driveAdvice.Count > 0)
        {
            string drives = string.Join(" and ", driveAdvice.Select(a => a.Id["drive-".Length..]));
            return new Verdict(
                driveAdvice.Count == 1 ? $"{drives} is running low on free space." : $"{drives} are running low on free space.",
                $"CPU and memory look steady: {Pct(cpu.Mean)} and {Pct(mem.Mean)} on average over {window}. " +
                "The Storage tab shows each drive.",
                VerdictTone.Review, "Review");
        }

        // No suggestions. Did anything cross the line briefly?
        var peaks = new List<(string Name, double Max)>();
        if (cpu.Max is { } cm && cm >= Threshold) peaks.Add(("CPU", cm));
        if (mem.Max is { } mm && mm >= Threshold) peaks.Add(("Memory", mm));
        if (peaks.Count > 0)
        {
            var (name, max) = peaks.OrderByDescending(p => p.Max).First();
            return new Verdict(
                $"{name} peaked at {max:0}%, then eased off.",
                $"Averages over {window}: CPU {Pct(cpu.Mean)}, memory {Pct(mem.Mean)}. " +
                "Short peaks are normal while apps load or work.",
                VerdictTone.Spike, "Peaked");
        }

        return new Verdict(
            "Nothing is under sustained load.",
            $"Over {window}, CPU averaged {Pct(cpu.Mean)} and memory {Pct(mem.Mean)}. {TopCpuClause(input)}".TrimEnd(),
            VerdictTone.Calm, "Steady");
    }

    /// <summary>"the last minute", "the last 3 minutes", or seconds for short windows.</summary>
    public static string DescribeWindow(double seconds)
    {
        if (seconds < 90) return seconds >= 55 ? "the last minute" : $"the last {seconds:0} seconds";
        return $"the last {Math.Round(seconds / 60.0):0} minutes";
    }

    private static string TopCpuClause(NarrativeInput input)
        => input.TopCpu is { } t && t.Percent >= 0.5
            ? $"{t.Name} is the busiest app at {t.Percent:0.#}% of the whole PC."
            : "";

    private static string TopMemoryClause(NarrativeInput input)
        => input.TopMemory is { } t
            ? $"{t.Name} holds the most private memory ({t.Bytes / 1073741824.0:0.0} GiB)."
            : "";

    private static string Pct(double? v) => v is { } x ? $"{x:0}%" : "unavailable";
}
