namespace Epic.Index.Domain;

/// <summary>
/// Holds the rule that a statement quotes the documents it cites, word for word.
/// </summary>
/// <remarks>
/// The rule reads no storage. Its caller gathers the citations with <see cref="ByDocument"/>, reads the text of each
/// cited document and hands it to <see cref="RequireQuoted"/>.
/// </remarks>
public static class DossierCitations
{
    /// <summary>
    /// Gathers the citations of uploaded documents, one group for each cited document, in the order of first use.
    /// </summary>
    /// <param name="statements">The statement revisions of a composition.</param>
    /// <returns>Each cited document with the statements that cite it. A source without a document is left out.</returns>
    public static IReadOnlyList<DocumentCitations> ByDocument(IEnumerable<StatementRevision> statements)
    {
        ArgumentNullException.ThrowIfNull(statements);
        return [.. statements
            .SelectMany(static statement => statement.SourceReferences.Select(source => new StatementCitation(statement.StatementId, source)))
            .Where(static citation => citation.Source.DocumentId is not null)
            .GroupBy(static citation => citation.Source.DocumentId!)
            .Select(static cited => new DocumentCitations(cited.Key, [.. cited]))];
    }

    /// <summary>
    /// Requires that the index holds the cited document and that the document holds every quoted passage exactly.
    /// </summary>
    /// <param name="cited">The citations of one document.</param>
    /// <param name="markdown">The text of the document, or null when the index of the dossier does not hold it.</param>
    /// <param name="cancellationToken">Cancels the search, also within one passage.</param>
    /// <exception cref="IndexRuleException">
    /// The index does not hold the document, or a passage differs from its text in a character, a space or a line ending.
    /// </exception>
    public static void RequireQuoted(DocumentCitations cited, string? markdown, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(cited);
        string documentId = cited.Document.Value;
        if (markdown is null)
        {
            throw new IndexRuleException(
                $"Statement {cited.Citations[0].StatementId} cites document {documentId}, which is unavailable in this index.");
        }

        // Many statements can quote one passage. It is looked for once.
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (StatementCitation citation in cited.Citations)
        {
            string passage = citation.Source.ExactPassage;
            if (found.Add(passage) && !PassageSearch.Holds(markdown, passage, cancellationToken))
            {
                throw new IndexRuleException($"Statement {citation.StatementId} quotes a passage that document {documentId} does not hold. " +
                    "Quote the text of the document exactly, with its spaces and line endings.");
            }
        }
    }
}
