using System.Text.RegularExpressions;

namespace LocalPulse.Core.Collection;

/// <summary>
/// Pure GPU busy% aggregation, extracted from <see cref="DetailCollector"/> so it can be
/// unit-tested without WMI. Matches collector.ps1: strip the "pid_N_" prefix from each
/// GPUEngine instance name, sum utilization per engine, and report the busiest engine.
/// </summary>
public static class GpuAggregation
{
    private static readonly Regex EnginePidPrefix = new(@"^pid_\d+_", RegexOptions.Compiled);

    /// <summary>Strip a leading "pid_N_" from a GPUEngine instance name.</summary>
    public static string EngineName(string rawName) => EnginePidPrefix.Replace(rawName ?? string.Empty, string.Empty);

    /// <summary>
    /// Busiest engine utilization, clamped to 0..100, or null when there are no rows
    /// (no evidence is never reported as 0%). Non-finite utilizations are ignored.
    /// </summary>
    public static double? BusiestEngine(IEnumerable<(string Name, double Utilization)> rows)
    {
        var groups = new Dictionary<string, double>();
        foreach (var (name, util) in rows)
        {
            var engine = EngineName(name);
            var u = double.IsFinite(util) ? util : 0;
            groups[engine] = groups.TryGetValue(engine, out var acc) ? acc + u : u;
        }
        if (groups.Count == 0) return null;
        return Math.Clamp(groups.Values.Max(), 0, 100);
    }
}
