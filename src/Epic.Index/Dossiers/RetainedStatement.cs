namespace Epic.Index;

/// <summary>
/// A statement revision as a dossier retains it.
/// </summary>
/// <param name="statementId">The statement the revision belongs to.</param>
/// <param name="markdown">The retained content.</param>
/// <param name="readSources">Reads the retained sources. It fails when the stored sources cannot be read.</param>
public sealed class RetainedStatement(Guid statementId, string markdown, Func<SourceReferenceDraft[]> readSources)
{
    /// <summary>
    /// The statement the revision belongs to.
    /// </summary>
    public Guid StatementId { get; } = statementId;

    /// <summary>
    /// The retained content.
    /// </summary>
    public string Markdown { get; } = markdown;

    /// <summary>
    /// Reads the retained sources, in their saved order.
    /// </summary>
    /// <returns>The sources of the revision.</returns>
    /// <remarks>Read last, after the statement and the content were found equal: sources are compared by value.</remarks>
    public SourceReferenceDraft[] ReadSources() => readSources();
}
