using System.Text.Json.Serialization;

namespace Epic.Labs.Findings.Domain.Code;

/// <summary>
/// Retains authored code evidence with its source placement.
/// </summary>
/// <remarks>Immutable and safe for concurrent reads. Authored text is retained without normalization.</remarks>
public sealed record CodeExcerpt
{
    /// <summary>
    /// Source placement; admission must be checked separately.
    /// </summary>
    public CodeReference CodeReference { get; }
    /// <summary>
    /// Exact nonblank excerpt, including supplied whitespace and line endings.
    /// </summary>
    public string Text { get; }

    /// <summary>
    /// Identifies this excerpt within its content revision when steps cite it.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; }

    /// <summary>
    /// Preserves supplied facts and rejects structurally incomplete input.
    /// </summary>
    /// <param name="codeReference">Source placement; admission must be checked separately.</param>
    /// <param name="text">Exact nonblank excerpt, including supplied whitespace and line endings.</param>
    /// <param name="id">Optional identity scoped to the content revision.</param>
    /// <exception cref="ArgumentException">A required value is absent or related source values disagree.</exception>
    public CodeExcerpt(CodeReference codeReference, string text, string? id = null)
    {
        CodeReference = codeReference ?? throw new ArgumentNullException(nameof(codeReference));
        Text = DomainGuard.Text(text, nameof(text));
        Id = id is null ? null : DomainGuard.Text(id, nameof(id));

    }
}
