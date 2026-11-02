using LocalPulse.Core.Telemetry;

namespace LocalPulse.Core.Rules;

/// <summary>
/// Deterministic recommendation engine. This is a faithful port of the original
/// <c>rules.mjs</c>: same thresholds, same windows, same wording and ids, so the
/// pinned behavior tests carry over unchanged.
///
/// Thresholds (heuristics, not diagnoses):
///  - sustained signal = at least 10 samples spanning at least 30s, all usable;
///  - memory / CPU advice at mean >= 85% over that window;
///  - drive review at free/total &lt; 15% when details are fresh (&lt; 35s old).
/// Missing (non-usable) readings can never satisfy "sustained" and therefore
/// cannot trigger advice (plan 9.2).
/// </summary>
public static class RuleEngine
{
    private const double SustainThresholdPercent = 85.0;
    private const double DriveReviewFraction = 0.15;
    private static readonly TimeSpan RecencyWindow = TimeSpan.FromMilliseconds(65_000);
    private static readonly TimeSpan MinSustainSpan = TimeSpan.FromMilliseconds(30_000);
    private static readonly TimeSpan DetailFreshness = TimeSpan.FromMilliseconds(35_000);
    private const int MinSustainSamples = 10;

    public static IReadOnlyList<Recommendation> Suggest(
        IReadOnlyList<SystemSample> samples,
        DetailSnapshot? details,
        DateTimeOffset now)
    {
        var advice = new List<Recommendation>();

        // recent = samples within the last 65 seconds, in time order.
        var recent = samples.Where(s => now - s.Time < RecencyWindow).ToList();

        if (IsSustained(recent, s => s.MemoryPercent) &&
            Mean(recent, s => s.MemoryPercent) is { } memMean && memMean >= SustainThresholdPercent)
        {
            var seconds = SpanSeconds(recent);
            advice.Add(new Recommendation
            {
                Id = "memory",
                Level = RecommendationLevel.Attention,
                Title = "Give your memory some room",
                Evidence = $"Memory averaged {memMean:0}% over {seconds:0} seconds.",
                Action = "Save your work, then close unused browser tabs or apps you recognize. Use the process list to find large working sets. Check whether usage and responsiveness improve.",
                Note = "High memory use alone does not prove a slowdown; Windows also uses RAM for caching.",
                Confidence = "high utilization observed",
                ObservationSeconds = seconds,
                VerificationRecipe = "Run a before/after session: note available RAM, close an optional app, then compare available RAM over a matching window.",
            });
        }

        if (IsSustained(recent, s => s.Cpu) &&
            Mean(recent, s => s.Cpu) is { } cpuMean && cpuMean >= SustainThresholdPercent)
        {
            var seconds = SpanSeconds(recent);
            advice.Add(new Recommendation
            {
                Id = "cpu",
                Level = RecommendationLevel.Attention,
                Title = "Your processor has a sustained workload",
                Evidence = $"CPU averaged {cpuMean:0}% during the observation window.",
                Action = "Check the CPU-sorted process list. If a download, build, or export is expected, let it finish. Otherwise pause optional work in the app itself.",
                Note = "High CPU use is normal during demanding tasks. Do not stop unfamiliar Windows processes.",
                Confidence = "high utilization observed",
                ObservationSeconds = seconds,
                VerificationRecipe = "Identify the top CPU process; if it is optional work you can pause, compare sustained CPU over a matching window afterward.",
            });
        }

        if (details is not null && now - details.Time < DetailFreshness)
        {
            foreach (var d in details.Drives)
            {
                if (d.Total > 0 && d.Free / d.Total < DriveReviewFraction)
                {
                    var freeGiB = d.Free / 1073741824.0;
                    var pct = 100.0 * d.Free / d.Total;
                    advice.Add(new Recommendation
                    {
                        Id = $"drive-{d.Name}",
                        Level = RecommendationLevel.Attention,
                        Title = $"Review space on {d.Name}",
                        Evidence = $"{freeGiB:0.0} GiB free ({pct:0}%).",
                        Action = "Open Windows Settings → System → Storage. Review temporary files and large personal files before removing anything.",
                        Note = "The 15% threshold is a review prompt, not a diagnosis. Back up files you need.",
                        Confidence = "storage review prompt",
                        VerificationRecipe = "After clearing supported temporary files, re-measure free space; do not equate preview size with space actually recovered.",
                    });
                }
            }
        }

        return advice;
    }

    /// <summary>
    /// A signal is "sustained" when there are at least 10 recent samples, the window
    /// they span is at least 30 seconds, and every selected reading is usable.
    /// Equivalent to the original: recent.length &gt;= 10 &amp;&amp; span &gt;= 30s &amp;&amp; every finite.
    /// </summary>
    private static bool IsSustained(IReadOnlyList<SystemSample> recent, Func<SystemSample, Metric> selector)
    {
        if (recent.Count < MinSustainSamples) return false;
        if (recent[^1].Time - recent[0].Time < MinSustainSpan) return false;
        return recent.All(s => selector(s).IsUsable);
    }

    private static double? Mean(IReadOnlyList<SystemSample> recent, Func<SystemSample, Metric> selector)
    {
        if (recent.Count == 0) return null;
        double sum = 0;
        foreach (var s in recent)
        {
            if (selector(s).Value is not { } v) return null;
            sum += v;
        }
        return sum / recent.Count;
    }

    private static double SpanSeconds(IReadOnlyList<SystemSample> recent)
        => recent.Count > 1 ? (recent[^1].Time - recent[0].Time).TotalMilliseconds / 1000.0 : 0;
}
