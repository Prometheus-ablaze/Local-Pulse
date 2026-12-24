namespace LocalPulse.Core.Experiments;

/// <summary>
/// Small, dependency-free statistics used by experiment mode. Non-finite inputs
/// are dropped (missing readings are excluded, never treated as zero).
/// </summary>
public static class Statistics
{
    /// <summary>
    /// Two-sided Mann-Whitney U test. U is the statistic of sample <paramref name="a"/>.
    /// Uses mid-ranks for ties and the normal approximation with tie and continuity
    /// correction. Empty input (or zero variance) gives p = 1.
    /// </summary>
    public static MannWhitneyResult MannWhitneyU(IReadOnlyList<double> a, IReadOnlyList<double> b)
    {
        var xa = Clean(a);
        var xb = Clean(b);
        int n1 = xa.Length, n2 = xb.Length;
        if (n1 == 0 || n2 == 0) return new MannWhitneyResult(0, 0, 1);

        int n = n1 + n2;
        var all = new (double Value, bool FromA)[n];
        for (int i = 0; i < n1; i++) all[i] = (xa[i], true);
        for (int i = 0; i < n2; i++) all[n1 + i] = (xb[i], false);
        Array.Sort(all, (p, q) => p.Value.CompareTo(q.Value));

        double rankSumA = 0, tieTerm = 0;
        int k = 0;
        while (k < n)
        {
            int j = k;
            while (j + 1 < n && all[j + 1].Value == all[k].Value) j++;
            double midRank = (k + j) / 2.0 + 1.0; // ranks are 1-based
            int t = j - k + 1;
            if (t > 1) tieTerm += (double)t * t * t - t;
            for (int m = k; m <= j; m++) if (all[m].FromA) rankSumA += midRank;
            k = j + 1;
        }

        double u = rankSumA - n1 * (n1 + 1) / 2.0;
        double mu = n1 * (double)n2 / 2.0;
        double variance = n1 * (double)n2 / 12.0 * ((n + 1) - tieTerm / (n * (double)(n - 1)));
        if (!(variance > 0)) return new MannWhitneyResult(u, 0, 1);

        double d = u - mu;
        double corrected = Math.Max(Math.Abs(d) - 0.5, 0) * Math.Sign(d);
        double z = corrected / Math.Sqrt(variance);
        double p = 2.0 * (1.0 - NormalCdf(Math.Abs(z)));
        return new MannWhitneyResult(u, z, Math.Clamp(p, 0, 1));
    }

    /// <summary>
    /// Percentile bootstrap confidence interval for mean(after) − mean(baseline).
    /// Deterministic for a given <paramref name="seed"/>. Returns (NaN, NaN) if either sample is empty.
    /// </summary>
    public static (double Lower, double Upper) BootstrapMeanDiffCi(IReadOnlyList<double> baseline, IReadOnlyList<double> after, int iterations = 2000, double confidence = 0.95, int seed = 0)
    {
        var xb = Clean(baseline);
        var xa = Clean(after);
        if (xb.Length == 0 || xa.Length == 0) return (double.NaN, double.NaN);
        if (iterations < 1) iterations = 1;
        confidence = Math.Clamp(confidence, 0.0, 1.0);

        var rng = new Random(seed);
        var diffs = new double[iterations];
        for (int i = 0; i < iterations; i++)
            diffs[i] = ResampleMean(xa, rng) - ResampleMean(xb, rng);
        Array.Sort(diffs);

        double alpha = 1.0 - confidence;
        return (Percentile(diffs, alpha / 2), Percentile(diffs, 1 - alpha / 2));
    }

    /// <summary>Cliff's delta: (#(a&gt;b) − #(a&lt;b)) / (n_a × n_b), in −1..1. Empty input gives 0.</summary>
    public static double CliffsDelta(IReadOnlyList<double> a, IReadOnlyList<double> b)
    {
        var xa = Clean(a);
        var xb = Clean(b);
        if (xa.Length == 0 || xb.Length == 0) return 0;
        long greater = 0, less = 0;
        foreach (var x in xa)
            foreach (var y in xb)
            {
                if (x > y) greater++;
                else if (x < y) less++;
            }
        return (greater - less) / ((double)xa.Length * xb.Length);
    }

    /// <summary>Standard normal cumulative distribution function.</summary>
    public static double NormalCdf(double z) => 0.5 * (1.0 + Erf(z / Math.Sqrt(2.0)));

    /// <summary>Error function, Abramowitz &amp; Stegun 7.1.26 (max abs error about 1.5e-7).</summary>
    public static double Erf(double x)
    {
        double sign = Math.Sign(x);
        x = Math.Abs(x);
        const double a1 = 0.254829592, a2 = -0.284496736, a3 = 1.421413741, a4 = -1.453152027, a5 = 1.061405429, p = 0.3275911;
        double t = 1.0 / (1.0 + p * x);
        double y = 1.0 - ((((a5 * t + a4) * t + a3) * t + a2) * t + a1) * t * Math.Exp(-x * x);
        return sign * y;
    }

    public static double Mean(IReadOnlyList<double> values)
    {
        var x = Clean(values);
        return x.Length == 0 ? double.NaN : x.Average();
    }

    private static double ResampleMean(double[] x, Random rng)
    {
        double sum = 0;
        for (int i = 0; i < x.Length; i++) sum += x[rng.Next(x.Length)];
        return sum / x.Length;
    }

    private static double Percentile(double[] sorted, double q)
    {
        if (sorted.Length == 1) return sorted[0];
        double pos = q * (sorted.Length - 1);
        int lo = (int)Math.Floor(pos);
        int hi = Math.Min(lo + 1, sorted.Length - 1);
        double frac = pos - lo;
        return sorted[lo] + (sorted[hi] - sorted[lo]) * frac;
    }

    private static double[] Clean(IReadOnlyList<double>? values)
        => values is null ? Array.Empty<double>() : values.Where(v => !double.IsNaN(v) && !double.IsInfinity(v)).ToArray();
}
