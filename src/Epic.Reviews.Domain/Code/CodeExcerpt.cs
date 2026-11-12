using System.Text.Json.Serialization;

namespace Epic.Reviews.Domain.Code;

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
    /// Retains a captured snippet and optional revision-local identity without checking live source text.
    /// </summary>
    /// <param name="codeReference">Source placement; admission must be checked separately.</param>
    /// <param name="text">Exact nonblank excerpt, including supplied whitespace and line endings.</param>
    /// <param name="id">Optional identity scoped to the content revision.</param>
    /// <exception cref="ArgumentNullException">The code reference or text is null.</exception>
    /// <exception cref="ArgumentException">The text or a supplied excerpt ID is blank.</exception>
    public CodeExcerpt(CodeReference codeReference, string text, string? id = null)
    {
        CodeReference = codeReference ?? throw new ArgumentNullException(nameof(codeReference));
        Text = DomainGuard.Text(text, nameof(text));
        Id = id is null ? null : DomainGuard.Text(id, nameof(id));

    }
}
