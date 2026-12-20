namespace LocalPulse.Core.Baseline;

/// <summary>Builds a 7×24 (DayOfWeek × hour) grid of the max p95 per cell.</summary>
public static class HeatmapBuilder
{
    public static HeatmapModel Build(IEnumerable<HourlyAggregate> hours, string metric)
    {
        ArgumentNullException.ThrowIfNull(hours);
        var key = metric?.Trim().ToLowerInvariant();
        Func<HourlyAggregate, double> pick = key switch
        {
            "cpu" => h => h.CpuP95,
            "memory" => h => h.MemoryP95,
            _ => throw new ArgumentException("metric must be \"cpu\" or \"memory\"", nameof(metric)),
        };

        var cells = new double?[7, 24];
        foreach (var h in hours)
        {
            double v = pick(h);
            if (!double.IsFinite(v)) continue; // missing hour: excluded, never zero
            int d = (int)h.HourStart.DayOfWeek, hr = h.HourStart.Hour; // in the aggregate's own offset
            cells[d, hr] = cells[d, hr] is { } cur ? Math.Max(cur, v) : v;
        }
        return new HeatmapModel(cells, key!);
    }
}
