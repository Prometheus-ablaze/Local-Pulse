namespace LocalPulse.Core.Telemetry;

/// <summary>
/// A single structured metric reading (plan 2.1). Carries its own value,
/// unit, source, availability status, when it was taken, and the nominal
/// collection interval that produced it.
///
/// Use the factory helpers rather than the constructor so the availability
/// status and value stay consistent: an unavailable metric has no numeric value.
/// </summary>
public readonly record struct Metric(
    double? Value,
    string Unit,
    string Source,
    Availability Status,
    DateTimeOffset Timestamp,
    TimeSpan Interval)
{
    /// <summary>True only when the reading is <see cref="Availability.Valid"/> and numeric.</summary>
    public bool IsUsable => Status == Availability.Valid && Value is { } v && !double.IsNaN(v) && !double.IsInfinity(v);

    public static Metric Valid(double value, string unit, string source, DateTimeOffset at, TimeSpan interval)
        => new(value, unit, source, Availability.Valid, at, interval);

    public static Metric Unavailable(string unit, string source, DateTimeOffset at, TimeSpan interval)
        => new(null, unit, source, Availability.Unavailable, at, interval);

    public static Metric AccessDenied(string unit, string source, DateTimeOffset at, TimeSpan interval)
        => new(null, unit, source, Availability.AccessDenied, at, interval);

    public static Metric WarmingUp(string unit, string source, DateTimeOffset at, TimeSpan interval)
        => new(null, unit, source, Availability.WarmingUp, at, interval);

    /// <summary>Return a copy marked <see cref="Availability.Stale"/>, keeping the last value for display.</summary>
    public Metric AsStale() => this with { Status = Availability.Stale };
}
