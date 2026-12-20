using LocalPulse.Core.Telemetry;

namespace LocalPulse.Core.Analytics;

/// <summary>
/// All running instances of one executable name, added together. CPU and private
/// bytes add meaningfully across instances; working set does not (shared pages are
/// counted once per process), so <see cref="WorkingSetBytes"/> is an upper bound.
/// </summary>
public sealed record ProcessGroup
{
    public required string Name { get; init; }
    public required int Instances { get; init; }

    /// <summary>Sum of valid per-instance CPU, or null when no instance has a valid reading yet.</summary>
    public double? CpuPercent { get; init; }

    /// <summary>Sum of valid private bytes, or null when none were readable.</summary>
    public double? PrivateBytes { get; init; }

    /// <summary>Sum of working sets. Overlaps where instances share pages.</summary>
    public double? WorkingSetBytes { get; init; }

    /// <summary>The first accessible executable path among the instances.</summary>
    public string? ExecutablePath { get; init; }
}

public static class ProcessGrouping
{
    /// <summary>Group processes by name (case-insensitive), keeping unreadable values as null.</summary>
    public static IReadOnlyList<ProcessGroup> ByName(IEnumerable<ProcessSample> processes)
    {
        return processes
            .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Select(g => new ProcessGroup
            {
                Name = g.First().Name,
                Instances = g.Count(),
                CpuPercent = SumUsable(g.Select(p => p.Cpu)),
                PrivateBytes = SumUsable(g.Select(p => p.PrivateBytes)),
                WorkingSetBytes = SumUsable(g.Select(p => p.WorkingSet)),
                ExecutablePath = g.Select(p => p.ExecutablePath).FirstOrDefault(p => !string.IsNullOrEmpty(p)),
            })
            .ToList();
    }

    private static double? SumUsable(IEnumerable<Metric> metrics)
    {
        double sum = 0;
        bool any = false;
        foreach (var m in metrics)
        {
            if (!m.IsUsable) continue;
            sum += m.Value!.Value;
            any = true;
        }
        return any ? sum : null;
    }
}
