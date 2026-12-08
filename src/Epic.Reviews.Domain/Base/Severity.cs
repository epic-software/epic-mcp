using System.Text.Json.Serialization;
using Epic.Primitives;

namespace Epic.Reviews.Domain;

/// <summary>
/// Gives Flags and Findings one severity scale.
/// </summary>
/// <remarks>Authors choose the impact classification. The domain does not calculate severity from evidence.</remarks>
[JsonConverter(typeof(JsonStringEnumConverter<SeverityLevel>))]
public enum SeverityLevel
{
    /// <summary>
    /// Supplies the display fallback for retained labels outside the supported scale.
    /// </summary>
    Medium,
    /// <summary>
    /// Identifies an authored Critical classification.
    /// </summary>
    Critical,
    /// <summary>
    /// Identifies an authored High classification.
    /// </summary>
    High,
    /// <summary>
    /// Identifies an authored Low classification.
    /// </summary>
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
    /// Places the retained label on the current scale.
    /// </summary>
    /// <value>The level the label names, compared without case, or Medium for a historical label outside the scale.</value>
    [JsonIgnore]
    public SeverityLevel Level => Enum.TryParse(LevelName(Value), out SeverityLevel level) ? level : SeverityLevel.Medium;

    /// <summary>
    /// Validates and canonicalizes a newly authored severity.
    /// </summary>
    /// <param name="value">Critical, High, Medium or Low, compared without case and without trimming.</param>
    /// <exception cref="InputRuleException">The value does not name a supported level, including null or blank input.</exception>
    public Severity(string value) : this(value, retainValue: false)
    {
    }

    private Severity(string value, bool retainValue) => Value = retainValue
        ? DomainGuard.Text(value, nameof(value))
        : LevelName(value) ?? throw new InputRuleException("Choose Critical, High, Medium or Low.", nameof(value));

    /// <summary>
    /// Restores the original label for digest verification before presenting it on the current scale.
    /// </summary>
    /// <param name="value">Nonblank persisted label, preserved without current-scale normalization.</param>
    /// <returns>A retained value whose digest bytes stay unchanged; DisplayValue supplies the current fallback.</returns>
    /// <exception cref="InputRuleException">The retained label is blank.</exception>
    public static Severity FromRetained(string value) => new(value, retainValue: true);

    private static string? LevelName(string value) =>
        Enum.GetNames<SeverityLevel>().FirstOrDefault(name => name.Equals(value, StringComparison.OrdinalIgnoreCase));
}
