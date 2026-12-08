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
    /// <exception cref="ArgumentNullException">The code reference is null.</exception>
    /// <exception cref="ReviewRuleException">The text is missing or blank, or a supplied excerpt ID is blank.</exception>
    public CodeExcerpt(CodeReference codeReference, string text, string? id = null)
    {
        CodeReference = codeReference ?? throw new ArgumentNullException(nameof(codeReference));
        Text = DomainGuard.Text(text, nameof(text));
        Id = id is null ? null : DomainGuard.Text(id, nameof(id));
    }

    /// <summary>
    /// Counts the captured lines, treating CRLF, CR and LF as one line break each.
    /// </summary>
    /// <value>At least one, because the excerpt text is never blank.</value>
    [JsonIgnore]
    public int LineCount => Text.ReplaceLineEndings("\n").Split('\n').Length;

    /// <summary>
    /// Decides whether a line span lies inside the source lines this excerpt captured.
    /// </summary>
    /// <param name="repositoryKey">The repository the span was observed in.</param>
    /// <param name="commit">The source revision the span was observed at, compared ordinally.</param>
    /// <param name="path">The file path of the span, compared ordinally.</param>
    /// <param name="startLine">The first line of the span, one-based.</param>
    /// <param name="endLine">The last line of the span, inclusive.</param>
    /// <returns>
    /// True when repository, commit and path match, the authored range has numeric bounds, and the span
    /// starts at or after the first captured line and ends at or before the last captured line. The last
    /// captured line follows from the first line and <see cref="LineCount"/>, not from the authored end.
    /// </returns>
    /// <exception cref="ArgumentNullException">The repository key is null.</exception>
    public bool Covers(RepositoryKey repositoryKey, string commit, string path, int startLine, int endLine)
    {
        ArgumentNullException.ThrowIfNull(repositoryKey);
        return CodeReference.RepositoryKey == repositoryKey
            && CodeReference.Commit == commit
            && CodeReference.Path == path
            && CodeReference.Lines is { } lines
            && lines.TryGetBounds(out int firstLine, out _)
            && startLine >= firstLine
            && endLine < (long)firstLine + LineCount;
    }
}
