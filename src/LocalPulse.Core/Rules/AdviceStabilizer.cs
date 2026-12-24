using LocalPulse.Core.Telemetry;

namespace LocalPulse.Core.Rules;

/// <summary>
/// Hysteresis + cooldown so advice doesn't flicker (plan T6).
///
/// A recommendation that appears in the raw rule output is shown immediately. When it
/// drops out of the raw output, its last version keeps being shown until BOTH:
/// <list type="bullet">
/// <item>for "memory"/"cpu", the mean of the matching metric over usable samples in the
/// last <see cref="ReleaseWindow"/> is below <see cref="ReleasePercent"/> (or there are no
/// usable samples — missing readings are never treated as zero or as evidence to hold);</item>
/// <item>at least <see cref="Cooldown"/> has passed since it was last present in raw output.</item>
/// </list>
/// Drive advice ("drive-*") and any other ids use the cooldown alone. Output order is the
/// raw order first, then held items in the order they were first seen.
/// The stabilizer never invents advice: it only re-shows something the rules produced.
/// </summary>
public sealed class AdviceStabilizer
{
    public static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan ReleaseWindow = TimeSpan.FromSeconds(65);
    public const double ReleasePercent = 80;

    private sealed record Held(Recommendation Last, DateTimeOffset LastSeen, long Order);

    private readonly Dictionary<string, Held> _held = new();
    private long _nextOrder;

    public IReadOnlyList<Recommendation> Stabilize(IReadOnlyList<Recommendation> raw, IReadOnlyList<SystemSample> history, DateTimeOffset now)
    {
        var result = new List<Recommendation>(raw.Count);
        var present = new HashSet<string>();

        foreach (var rec in raw)
        {
            if (!present.Add(rec.Id)) continue;
            var order = _held.TryGetValue(rec.Id, out var existing) ? existing.Order : _nextOrder++;
            _held[rec.Id] = new Held(rec, now, order);
            result.Add(rec);
        }

        var released = new List<string>();
        foreach (var (id, held) in _held.OrderBy(kv => kv.Value.Order))
        {
            if (present.Contains(id)) continue;
            if (CanRelease(id, held, history, now)) released.Add(id);
            else result.Add(held.Last);
        }
        foreach (var id in released) _held.Remove(id);

        return result;
    }

    private static bool CanRelease(string id, Held held, IReadOnlyList<SystemSample> history, DateTimeOffset now)
    {
        if (now - held.LastSeen < Cooldown) return false;

        Func<SystemSample, Metric>? select = id switch
        {
            "memory" => s => s.MemoryPercent,
            "cpu" => s => s.Cpu,
            _ => null,
        };
        if (select is null) return true;

        var mean = RecentMean(history, select, now);
        return mean is null || mean < ReleasePercent;
    }

    /// <summary>Mean of usable readings within <see cref="ReleaseWindow"/> of <paramref name="now"/>, or null if none.</summary>
    private static double? RecentMean(IReadOnlyList<SystemSample> history, Func<SystemSample, Metric> select, DateTimeOffset now)
    {
        double sum = 0;
        int n = 0;
        foreach (var s in history)
        {
            if (s.Time > now || now - s.Time > ReleaseWindow) continue;
            var m = select(s);
            if (!m.IsUsable) continue;
            sum += m.Value!.Value;
            n++;
        }
        return n == 0 ? null : sum / n;
    }
}
