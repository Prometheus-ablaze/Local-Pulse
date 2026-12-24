using LocalPulse.Core.Telemetry;

namespace LocalPulse.Core.Attribution;

/// <summary>
/// Groups processes by executable identity (T12). The key is the lower-cased full
/// executable path when known, else "name:" + lower-cased process name. Totals only
/// sum usable readings; a group whose members have no usable value gets null, never 0.
///
/// Two different programs can share a file name (two copies of node.exe, say). They stay
/// separate groups; <see cref="GroupForDisplay"/> also gives them distinct names.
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

    /// <summary>
    /// <see cref="Group"/> for display: groups that share a name gain enough of their folder
    /// to tell them apart, e.g. "Node (nodejs)" and "Node (editor)".
    /// </summary>
    public static IReadOnlyList<AppGroup> GroupForDisplay(IReadOnlyList<ProcessSample> processes)
    {
        var groups = Group(processes).ToList();
        foreach (var clash in groups.GroupBy(g => g.DisplayName, StringComparer.OrdinalIgnoreCase).Where(c => c.Count() > 1).ToList())
        {
            // With one known path there is nothing to confuse it with: only the unknown is labelled.
            var known = clash.Where(g => !string.IsNullOrWhiteSpace(g.Members[0].ExecutablePath)).ToList();
            var labels = clash.Except(known).ToDictionary(g => g.Key, _ => "path unknown");
            if (known.Count > 1)
            {
                var folders = known.ToDictionary(g => g.Key, g => Folders(g.Members[0].ExecutablePath));
                int deepest = Math.Max(1, folders.Values.Max(f => f.Length));
                for (int depth = 1; depth <= deepest; depth++)
                {
                    var tails = folders.ToDictionary(f => f.Key, f => string.Join("\\", f.Value.TakeLast(depth)));
                    bool distinct = tails.Values.Distinct(StringComparer.OrdinalIgnoreCase).Count() == tails.Count;
                    if (!distinct && depth < deepest) continue;
                    foreach (var (key, tail) in tails) labels[key] = tail.Length > 0 ? tail : "no folder";
                    break;
                }
            }
            for (int i = 0; i < groups.Count; i++)
                if (labels.TryGetValue(groups[i].Key, out var label))
                    groups[i] = groups[i] with { DisplayName = $"{groups[i].DisplayName} ({label})" };
        }
        return groups;
    }

    private static string[] Folders(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return Array.Empty<string>();
        var parts = path.Trim().Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
        return parts.Length <= 1 ? Array.Empty<string>() : parts[..^1];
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
