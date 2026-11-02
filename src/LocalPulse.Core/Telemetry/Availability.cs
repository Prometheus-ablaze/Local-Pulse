namespace LocalPulse.Core.Telemetry;

/// <summary>
/// Availability status for a single metric reading. This is the heart of the
/// project's "never turn missing into zero" rule (plan 2.1). A reading of 0 with
/// <see cref="Valid"/> is a real zero; any other status means the numeric value
/// must not be treated as data.
/// </summary>
public enum Availability
{
    /// <summary>A real, trustworthy reading. A value of 0 here is a genuine zero.</summary>
    Valid,

    /// <summary>The counter or source does not exist on this machine / driver.</summary>
    Unavailable,

    /// <summary>The source exists but the current user was denied access to it.</summary>
    AccessDenied,

    /// <summary>The source needs more samples before it can report (e.g. first CPU delta).</summary>
    WarmingUp,

    /// <summary>A previously valid reading that is now too old to trust.</summary>
    Stale,
}
