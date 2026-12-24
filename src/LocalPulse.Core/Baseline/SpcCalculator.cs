namespace LocalPulse.Core.Baseline;

/// <summary>Shewhart control limits and Western Electric run rules over a baseline.</summary>
public static class SpcCalculator
{
    /// <summary>Mean, sample standard deviation and ±3σ limits (lower clamped at 0). Non-finite values are ignored.</summary>
    public static ControlLimits Compute(IEnumerable<double> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var v = values.Where(double.IsFinite).ToList();
        int n = v.Count;
        if (n == 0) return new ControlLimits(0, 0, 0, 0, 0);
        double mean = v.Average();
        double sigma = 0;
        if (n >= 2)
        {
            double ss = v.Sum(x => (x - mean) * (x - mean));
            sigma = Math.Sqrt(ss / (n - 1));
        }
        return new ControlLimits(mean, sigma, Math.Max(0, mean - 3 * sigma), mean + 3 * sigma, n);
    }

    /// <summary>
    /// Indices breaking Western Electric rules 1–4. For rules 2 and 3 the points beyond the
    /// zone inside the qualifying window are flagged; for rule 4 all eight points are flagged.
    /// Zones use Mean ± kσ (not the clamped Lower). Rules 1–3 are skipped when σ is 0.
    /// Non-finite values never trigger and break runs.
    /// </summary>
    public static IReadOnlyList<int> WesternElectricViolations(IReadOnlyList<double> values, ControlLimits limits)
    {
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(limits);
        var hits = new SortedSet<int>();
        double mean = limits.Mean, s = limits.Sigma;
        int n = values.Count;

        // side: +1 above mean, -1 below, 0 on the mean or missing.
        int Side(int i) => !double.IsFinite(values[i]) ? 0 : Math.Sign(values[i] - mean);
        bool Beyond(int i, double k, int side) =>
            double.IsFinite(values[i]) && (side > 0 ? values[i] > mean + k * s : values[i] < mean - k * s);

        if (s > 0)
        {
            for (int i = 0; i < n; i++)
                if (Beyond(i, 3, 1) || Beyond(i, 3, -1)) hits.Add(i);

            WindowRule(2, 3, 2);
            WindowRule(4, 5, 1);
        }

        // Rule 4: 8 in a row on the same side of the mean.
        for (int end = 7; end < n; end++)
        {
            int side = Side(end);
            if (side == 0) continue;
            bool all = true;
            for (int j = end - 7; j <= end && all; j++) all = Side(j) == side;
            if (all) for (int j = end - 7; j <= end; j++) hits.Add(j);
        }

        return hits.ToList();

        void WindowRule(int needed, int window, double k)
        {
            for (int end = window - 1; end < n; end++)
                foreach (int side in new[] { 1, -1 })
                {
                    var inZone = new List<int>();
                    for (int j = end - window + 1; j <= end; j++)
                        if (Beyond(j, k, side)) inZone.Add(j);
                    if (inZone.Count >= needed) foreach (var j in inZone) hits.Add(j);
                }
        }
    }
}
