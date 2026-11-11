using System.Text.Json.Serialization;

namespace Epic.Labs.Findings.Domain;

/// <summary>
/// Gives Flags and Findings one severity scale.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<SeverityLevel>))]
public enum SeverityLevel
{
    /// <summary>Applies when evidence supports no stronger or weaker assessment.</summary>
    Medium,
    /// <summary>Records the highest impact on the workflow.</summary>
    Critical,
    /// <summary>Records a substantial impact on the workflow.</summary>
    High,
    /// <summary>Records a limited impact on the workflow.</summary>
    Low
}

/// <summary>
/// Records a severity while preserving the original bytes of retained review evidence.
/// </summary>
public sealed record Severity
{
    /// <summary>
    /// Preserves the value that participates in the immutable revision digest.
    /// </summary>
    public string Value { get; }

    /// <summary>
    /// Uses the default level for historical labels outside the current scale.
    /// </summary>
    [JsonIgnore]
    public string DisplayValue => LevelName(Value) ?? nameof(SeverityLevel.Medium);

    /// <summary>
    /// Validates and canonicalizes a newly authored severity.
    /// </summary>
    public Severity(string value) : this(value, retainValue: false)
    {
    }

    private Severity(string value, bool retainValue) => Value = retainValue
        ? DomainGuard.Text(value, nameof(value))
        : LevelName(value) ?? throw new ArgumentException("Choose Critical, High, Medium or Low.", nameof(value));

    /// <summary>
    /// Restores the original label for digest verification before presenting it on the current scale.
    /// </summary>
    internal static Severity FromRetained(string value) => new(value, retainValue: true);

    private static string? LevelName(string value) =>
        Enum.GetNames<SeverityLevel>().FirstOrDefault(name => name.Equals(value, StringComparison.OrdinalIgnoreCase));
}
