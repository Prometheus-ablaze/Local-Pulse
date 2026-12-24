namespace LocalPulse.Core.Attribution;

/// <summary>
/// Session receipts (T13): cumulative per-app cost. CPU percent is of the whole
/// machine, so CPU-seconds = pct/100 × interval seconds × logical processors.
/// Missing readings are skipped, never counted as zero.
/// </summary>
public sealed class ReceiptLedger
{
    private readonly int _logicalProcessors;
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    public ReceiptLedger(int logicalProcessors = 0)
    {
        _logicalProcessors = logicalProcessors > 0 ? logicalProcessors : Math.Max(1, Environment.ProcessorCount);
    }

    public void Record(IReadOnlyList<AppGroup> groups, DateTimeOffset now, TimeSpan interval)
    {
        if (groups is null) return;
        double seconds = Math.Max(0, interval.TotalSeconds);
        foreach (var g in groups)
        {
            if (!_entries.TryGetValue(g.Key, out var e))
            {
                e = new Entry { DisplayName = g.DisplayName, FirstSeen = now, LastSeen = now };
                _entries[g.Key] = e;
            }
            e.DisplayName = g.DisplayName;
            if (now < e.FirstSeen) e.FirstSeen = now;
            if (now > e.LastSeen) e.LastSeen = now;

            if (g.CpuPercent is { } cpu && !double.IsNaN(cpu) && !double.IsInfinity(cpu))
            {
                e.CpuSeconds += cpu / 100.0 * seconds * _logicalProcessors;
                e.CpuSum += cpu;
                e.CpuCount++;
            }
            if (g.PrivateBytes is { } pb && !double.IsNaN(pb) && pb > e.PeakPrivateBytes)
                e.PeakPrivateBytes = pb;
        }
    }

    public IReadOnlyList<AppReceipt> Receipts => _entries
        .Select(kv => new AppReceipt(
            kv.Key,
            kv.Value.DisplayName,
            kv.Value.CpuSeconds,
            kv.Value.PeakPrivateBytes,
            kv.Value.CpuCount > 0 ? kv.Value.CpuSum / kv.Value.CpuCount : 0,
            kv.Value.FirstSeen,
            kv.Value.LastSeen))
        .OrderByDescending(r => r.CpuSeconds)
        .ThenBy(r => r.Key, StringComparer.Ordinal)
        .ToList();

    private sealed class Entry
    {
        public string DisplayName = "";
        public double CpuSeconds;
        public double PeakPrivateBytes;
        public double CpuSum;
        public int CpuCount;
        public DateTimeOffset FirstSeen;
        public DateTimeOffset LastSeen;
    }
}
