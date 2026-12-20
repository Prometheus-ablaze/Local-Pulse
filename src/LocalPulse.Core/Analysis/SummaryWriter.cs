using LocalPulse.Core.Attribution;

namespace LocalPulse.Core.Analysis;

/// <summary>
/// Turns a <see cref="BottleneckVerdict"/> into one plain-language sentence (T16).
/// Deterministic for a given verdict, app list and "now". Never claims a speed-up.
/// </summary>
public static class SummaryWriter
{
    public const string Gathering = "Still gathering readings…";

    public static string Write(BottleneckVerdict verdict, IReadOnlyList<AppGroup> apps)
        => Write(verdict, apps, DateTimeOffset.UtcNow);

    /// <summary>Deterministic overload: the duration is measured from <c>verdict.Since</c> to <paramref name="now"/>.</summary>
    public static string Write(BottleneckVerdict verdict, IReadOnlyList<AppGroup>? apps, DateTimeOffset now)
    {
        apps ??= Array.Empty<AppGroup>();
        string dur = Duration(now - verdict.Since);

        switch (verdict.State)
        {
            case BottleneckState.InsufficientEvidence:
                return Gathering;

            case BottleneckState.CpuBound:
            {
                var top = TopBy(apps, a => a.CpuPercent);
                return $"CPU is the tightest resource and has been for {dur}"
                    + (top is null ? "." : $"; {top.DisplayName} is using the most CPU.");
            }

            case BottleneckState.MemoryPressured:
            {
                var top = TopBy(apps, a => a.PrivateBytes);
                return $"Memory is the tightest resource and has been for {dur}"
                    + (top is null ? "." : $"; {top.DisplayName} holds the most private memory.");
            }

            case BottleneckState.DiskBound:
                return $"Disk is the tightest resource and has been for {dur}.";

            case BottleneckState.Mixed:
                return $"{verdict.Headline}, and has been for {dur}.";

            default: // Idle
                return verdict.Headline == "System is mostly idle"
                    ? "The system is mostly idle; no resource is under sustained strain."
                    : "No resource is under sustained strain right now.";
        }
    }

    private static AppGroup? TopBy(IReadOnlyList<AppGroup> apps, Func<AppGroup, double?> key)
        => apps.Where(a => key(a) is { } v && !double.IsNaN(v) && v > 0)
               .OrderByDescending(a => key(a))
               .ThenBy(a => a.DisplayName, StringComparer.Ordinal)
               .FirstOrDefault();

    private static string Duration(TimeSpan t)
    {
        if (t < TimeSpan.FromMinutes(1)) return "under a minute";
        int minutes = (int)t.TotalMinutes;
        if (minutes < 120) return minutes == 1 ? "1 minute" : $"{minutes} minutes";
        int hours = (int)t.TotalHours;
        return $"{hours} hours";
    }
}
