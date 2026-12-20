using LocalPulse.Core.Telemetry;

namespace LocalPulse.Core.Attribution;

/// <summary>
/// Groups processes by executable identity (T12). The key is the lower-cased full
/// executable path when known, else "name:" + lower-cased process name. Totals only
/// sum usable readings; a group whose members have no usable value gets null, never 0.
/// </summary>
public static class AppGrouper
{
    public static IReadOnlyList<AppGroup> Group(IReadOnlyList<ProcessSample> processes)
    {
        if (processes is null || processes.Count == 0) return Array.Empty<AppGroup>();

        return processes
            .GroupBy(KeyFor)
            .Select(g =>
            {
                var members = g.ToList();
                var first = members[0];
                return new AppGroup(
                    g.Key,
                    FriendlyName(first.ExecutablePath, first.Name),
                    members,
                    SumUsable(members, p => p.Cpu),
                    SumUsable(members, p => p.WorkingSet),
                    SumUsable(members, p => p.PrivateBytes));
            })
            .OrderBy(g => g.PrivateBytes is null ? 1 : 0)
            .ThenByDescending(g => g.PrivateBytes ?? 0)
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Grouping key for one process.</summary>
    public static string KeyFor(ProcessSample p)
        => !string.IsNullOrWhiteSpace(p.ExecutablePath)
            ? p.ExecutablePath!.Trim().ToLowerInvariant()
            : "name:" + (p.Name ?? string.Empty).Trim().ToLowerInvariant();

    /// <summary>
    /// File name without extension with first letter capitalised; falls back to the
    /// process name unchanged when no path is known. Handles both '\' and '/' so
    /// Windows paths work when tests run on Linux.
    /// </summary>
    public static string FriendlyName(string? path, string name)
    {
        if (string.IsNullOrWhiteSpace(path)) return name;
        var file = path.Trim();
        int slash = file.LastIndexOfAny(new[] { '\\', '/' });
        if (slash >= 0) file = file[(slash + 1)..];
        int dot = file.LastIndexOf('.');
        if (dot > 0) file = file[..dot];
        if (file.Length == 0) return name;
        return char.ToUpperInvariant(file[0]) + file[1..];
    }

    private static double? SumUsable(IEnumerable<ProcessSample> members, Func<ProcessSample, Metric> pick)
    {
        double? total = null;
        foreach (var m in members)
        {
            var metric = pick(m);
            if (metric.IsUsable) total = (total ?? 0) + metric.Value!.Value;
        }
        return total;
    }
}
