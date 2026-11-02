namespace LocalPulse.Core.Rules;

/// <summary>Severity of a recommendation. "Attention" matches the original rules' only level.</summary>
public enum RecommendationLevel
{
    Info,
    Attention,
}

/// <summary>
/// A deterministic, evidence-first recommendation. The original five fields
/// (<see cref="Id"/>, <see cref="Level"/>, <see cref="Title"/>, <see cref="Evidence"/>,
/// <see cref="Action"/>, <see cref="Note"/>) are preserved exactly so ported tests
/// assert the same behavior. The remaining fields implement plan 8.1 and may be
/// left at their defaults by simple rules.
/// </summary>
public sealed record Recommendation
{
    public required string Id { get; init; }
    public required RecommendationLevel Level { get; init; }
    public required string Title { get; init; }
    public required string Evidence { get; init; }
    public required string Action { get; init; }
    public required string Note { get; init; }

    // --- plan 8.1 extensions (optional) ---

    /// <summary>Plain-language confidence description, e.g. "probable", "insufficient evidence".</summary>
    public string? Confidence { get; init; }

    /// <summary>How long the supporting signal has held, in seconds.</summary>
    public double? ObservationSeconds { get; init; }

    /// <summary>How to confirm whether the suggested action actually helped.</summary>
    public string? VerificationRecipe { get; init; }
}
