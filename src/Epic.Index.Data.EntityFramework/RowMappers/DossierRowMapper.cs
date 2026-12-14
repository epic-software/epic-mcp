using Epic.Index;
using Epic.Index.Data.EntityFramework.Rows;
using Epic.Index.Domain;

namespace Epic.Index.Data.EntityFramework.RowMappers;

/// <summary>
/// Maps dossier compositions to the rows of a revision and a stored revision back to its entry.
/// </summary>
/// <remarks>
/// A row is never changed after it is saved, so a new revision gets new rows. Every property of a row is
/// required, so a row that leaves one out does not compile. The functions hold no state and are safe
/// from any thread.
/// </remarks>
internal static class DossierRowMapper
{
    /// <summary>
    /// Writes the identity of a dossier as the row that binds it to its index.
    /// </summary>
    /// <param name="dossierId">The caller's dossier identity.</param>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <returns>A new row.</returns>
    internal static DossierRow ToRow(Guid dossierId, Guid workspace, string shortKey) => new()
    {
        DossierRowId = Guid.NewGuid(),
        DossierId = dossierId,
        WorkspaceId = workspace,
        IndexKey = shortKey
    };

    /// <summary>
    /// Writes an admitted composition as its revision row.
    /// </summary>
    /// <param name="revision">The admitted composition.</param>
    /// <param name="dossierRowId">The storage identity of the dossier that owns the composition.</param>
    /// <param name="workspace">The workspace that scopes the caller's revision identity.</param>
    /// <param name="mainPageRevision">The page revision that pins the entry page.</param>
    /// <param name="sequence">The place of the revision among the revisions of its dossier, starting at 1.</param>
    /// <param name="requestHash">The hash of the request that saves the composition.</param>
    /// <param name="actor">The account that saves the composition, or null when the host knows none.</param>
    /// <returns>A new row.</returns>
    internal static DossierRevisionRow ToRevisionRow(DossierRevision revision, Guid dossierRowId, Guid workspace, Guid mainPageRevision,
        int sequence, string requestHash, string? actor) => new()
        {
            RevisionRowId = Guid.NewGuid(),
            RevisionId = revision.RevisionId,
            DossierRowId = dossierRowId,
            WorkspaceId = workspace,
            MainRecordingRevisionId = mainPageRevision,
            Sequence = sequence,
            Title = revision.Dossier.Title,
            Description = revision.Dossier.Description,
            ExecutiveSummary = revision.Dossier.ExecutiveSummary,
            RequestHash = requestHash,
            CreatedAtUtc = revision.CreatedAt,
            CreatedBy = actor
        };

    /// <summary>
    /// Writes the place of a subpage in a composition as its row.
    /// </summary>
    /// <param name="link">The admitted link with its reading guidance and parent.</param>
    /// <param name="revisionRowId">The storage identity of the composition that pins the subpage.</param>
    /// <param name="dossierRowId">The storage identity of the dossier that owns the composition and the page.</param>
    /// <param name="position">The place of the subpage in the saved order, starting at 0.</param>
    /// <param name="pageRevision">The page revision that pins the subpage.</param>
    /// <returns>A new row.</returns>
    internal static DossierPageLinkRow ToLinkRow(DossierPageLink link, Guid revisionRowId, Guid dossierRowId, int position, Guid pageRevision) => new()
    {
        RevisionRowId = revisionRowId,
        Position = position,
        DossierRowId = dossierRowId,
        RecordingRevisionId = pageRevision,
        WhenToRead = link.WhenToRead,
        ParentPageId = link.ParentPageId
    };

    /// <summary>
    /// Writes the attachment of a document to a composition as its row.
    /// </summary>
    /// <param name="revisionRowId">The storage identity of the composition that attaches the document.</param>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="documentId">The attached document.</param>
    /// <returns>A new row.</returns>
    internal static DossierSourceRow ToSourceRow(Guid revisionRowId, Guid workspace, string shortKey, string documentId) => new()
    {
        RevisionRowId = revisionRowId,
        WorkspaceId = workspace,
        IndexKey = shortKey,
        DocumentId = documentId
    };

    /// <summary>
    /// Builds the revision that follows a retained one and keeps its title, description and entry page.
    /// </summary>
    /// <param name="previous">The current revision of the dossier.</param>
    /// <param name="revisionId">The caller's identity for the new revision.</param>
    /// <param name="executiveSummary">The executive summary of the new revision.</param>
    /// <param name="requestHash">The hash of the request that creates the new revision.</param>
    /// <param name="createdAt">The time of the save.</param>
    /// <param name="actor">The account that creates the new revision, or null when the host knows none.</param>
    /// <returns>A new row with the next sequence number.</returns>
    internal static DossierRevisionRow ToSuccessor(DossierRevisionRow previous, Guid revisionId, string executiveSummary,
        string requestHash, DateTimeOffset createdAt, string? actor) => new()
        {
            RevisionRowId = Guid.NewGuid(),
            RevisionId = revisionId,
            DossierRowId = previous.DossierRowId,
            WorkspaceId = previous.WorkspaceId,
            MainRecordingRevisionId = previous.MainRecordingRevisionId,
            Sequence = previous.Sequence + 1,
            Title = previous.Title,
            Description = previous.Description,
            ExecutiveSummary = executiveSummary,
            RequestHash = requestHash,
            CreatedAtUtc = createdAt,
            CreatedBy = actor
        };

    /// <summary>
    /// Repeats the pin of a subpage for another revision of the same dossier.
    /// </summary>
    /// <param name="link">The pin of a retained revision.</param>
    /// <param name="revisionRowId">The storage identity of the revision that repeats the pin.</param>
    /// <returns>A new row at the same place, for the same page revision and parent.</returns>
    internal static DossierPageLinkRow ToCopy(DossierPageLinkRow link, Guid revisionRowId) => new()
    {
        RevisionRowId = revisionRowId,
        Position = link.Position,
        DossierRowId = link.DossierRowId,
        RecordingRevisionId = link.RecordingRevisionId,
        WhenToRead = link.WhenToRead,
        ParentPageId = link.ParentPageId
    };

    /// <summary>
    /// Repeats the attachment of a document for another revision of the same dossier.
    /// </summary>
    /// <param name="source">The attachment of a retained revision.</param>
    /// <param name="revisionRowId">The storage identity of the revision that repeats the attachment.</param>
    /// <returns>A new row for the same document.</returns>
    internal static DossierSourceRow ToCopy(DossierSourceRow source, Guid revisionRowId) => new()
    {
        RevisionRowId = revisionRowId,
        WorkspaceId = source.WorkspaceId,
        IndexKey = source.IndexKey,
        DocumentId = source.DocumentId
    };

    /// <summary>
    /// Reads a stored revision as the entry callers get.
    /// </summary>
    /// <param name="dossierId">The caller's dossier identity.</param>
    /// <param name="revision">The stored revision.</param>
    /// <returns>The identity and metadata of the revision.</returns>
    internal static DossierEntry ToEntry(Guid dossierId, DossierRevisionRow revision) =>
        new(dossierId, revision.RevisionId, revision.Title, revision.Description);
}
