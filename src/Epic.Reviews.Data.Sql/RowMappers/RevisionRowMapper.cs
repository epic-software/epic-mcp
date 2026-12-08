using Epic.Reviews.Data.Sql.Rows;
using Epic.Reviews.Data.Sql.StoredFormats;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;

namespace Epic.Reviews.Data.Sql.RowMappers;

/// <summary>
/// Maps evidence revisions to rows and rows back to verified evidence.
/// </summary>
/// <remarks>
/// Reading goes through the validating constructor of the revision, so a row that breaks an evidence rule is
/// reported as <see cref="InvalidDataException"/> and never becomes domain state. The functions are pure and
/// safe from any thread.
/// </remarks>
internal static class RevisionRowMapper
{
    /// <summary>
    /// Writes an evidence revision as a row of one catalog repository.
    /// </summary>
    /// <param name="repositoryId">The stored identity of the catalog repository that owns the row.</param>
    /// <param name="revision">The immutable evidence.</param>
    /// <returns>A new row with the documents, the digest and the summary columns.</returns>
    internal static ContentRevisionRow ToRow(Guid repositoryId, ConcernContentRevision revision) => new()
    {
        RepositoryId = repositoryId,
        RevisionId = revision.Reference.RevisionId.Value,
        RepositoryKey = revision.Reference.Scope.RepositoryKey.Value,
        ReferenceJson = StoredDocuments.Write(revision.Reference),
        EvidenceSchemaVersion = revision.SchemaVersion,
        ContentJson = StoredDocuments.Write(revision.Content),
        BlockMetadata = revision.BlockMetadata,
        DigestSha256 = revision.Digest,
        ReportBytes = revision.GetReportBytes(),
        Title = revision.Content.Title,
        ShortDescription = revision.Content.ShortDescription,
        Severity = revision.Content.Severity.Value
    };

    /// <summary>
    /// Rebuilds an evidence revision and verifies it against the stored digest and summary columns.
    /// </summary>
    /// <param name="row">The stored row.</param>
    /// <returns>The verified revision.</returns>
    /// <exception cref="InvalidDataException">The row breaks an evidence rule, or its columns disagree with its documents.</exception>
    /// <exception cref="System.Text.Json.JsonException">A stored document is not JSON of the expected shape.</exception>
    internal static ConcernContentRevision ToRevision(ContentRevisionRow row)
    {
        try
        {
            RevisionReference reference = StoredDocuments.Read<RevisionReference>(row.ReferenceJson);
            ConcernContent content = StoredDocuments.Read<ConcernContent>(row.ContentJson);
            var revision = new ConcernContentRevision(reference, row.EvidenceSchemaVersion, content, row.ReportBytes, row.BlockMetadata);
            bool intact = revision.Digest == row.DigestSha256
                && reference.RevisionId.Value == row.RevisionId
                && reference.Scope.RepositoryKey.Value == row.RepositoryKey
                && content.Title == row.Title
                && content.ShortDescription == row.ShortDescription
                && content.Severity.Value == row.Severity;
            return intact ? revision : throw new InvalidDataException("Stored revision differs from retained evidence.");
        }
        catch (Exception error) when (error is ReviewRuleException or ArgumentException)
        {
            throw new InvalidDataException("Stored revision violates the evidence contract.", error);
        }
    }
}
