using Epic.Index;
using Epic.Index.Data.EntityFramework.Rows;
using Epic.Index.Data.EntityFramework.StoredFormats;
using Epic.Index.Domain;

namespace Epic.Index.Data.EntityFramework.RowMappers;

/// <summary>
/// Maps statement revisions to rows and stored statement revisions back to drafts.
/// </summary>
/// <remarks>The functions hold no state and are safe from any thread.</remarks>
internal static class StatementRowMapper
{
    /// <summary>
    /// Lists the captured sources of a statement in the shape its row stores.
    /// </summary>
    /// <param name="statement">The admitted statement revision.</param>
    /// <returns>One entry per source, in the order of the statement.</returns>
    internal static SourceReferenceDraft[] ToSources(StatementRevision statement) =>
        statement.SourceReferences.Select(SourceReferenceDraft.FromDomain).ToArray();

    /// <summary>
    /// Writes a statement revision as its row.
    /// </summary>
    /// <param name="statement">The admitted statement revision.</param>
    /// <param name="dossierRowId">The dossier that owns the statement.</param>
    /// <param name="sources">The captured sources of the statement, from <see cref="ToSources"/>.</param>
    /// <param name="createdAt">The time of the save.</param>
    /// <returns>A new row that holds the sources as a stored document.</returns>
    internal static DossierStatementRevisionRow ToRow(StatementRevision statement, Guid dossierRowId, SourceReferenceDraft[] sources,
        DateTimeOffset createdAt) => new()
        {
            DossierRowId = dossierRowId,
            StatementRevisionId = statement.RevisionId,
            StatementId = statement.StatementId,
            Markdown = statement.Content,
            Sources = StoredDocuments.Write(sources),
            CreatedAtUtc = createdAt
        };

    /// <summary>
    /// Reads a stored statement revision as the draft callers get.
    /// </summary>
    /// <param name="statement">The stored statement revision.</param>
    /// <returns>The statement with its wording and captured sources.</returns>
    /// <exception cref="InvalidDataException">The stored sources are the JSON null or hold an empty entry.</exception>
    /// <exception cref="System.Text.Json.JsonException">The stored sources are not JSON of the expected shape.</exception>
    internal static DossierStatementDraft ToDraft(DossierStatementRevisionRow statement) =>
        new(statement.StatementId, statement.StatementRevisionId, statement.Markdown,
            StoredDocuments.ReadList<SourceReferenceDraft>(statement.Sources));
}
