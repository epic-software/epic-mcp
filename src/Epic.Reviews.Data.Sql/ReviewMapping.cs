using Epic.Reviews.Contracts;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Projects retained labels onto the published query vocabulary.
/// </summary>
internal static class ReviewMapping
{
    /// <summary>
    /// Maps retained historical labels onto the current display scale.
    /// </summary>
    internal static ReviewSeverity Severity(string value) => value.ToLowerInvariant() switch
    {
        "critical" => ReviewSeverity.Critical,
        "high" => ReviewSeverity.High,
        "low" => ReviewSeverity.Low,
        _ => ReviewSeverity.Medium
    };

}
