using Epic.Index.Data.Sql.Rows;

namespace Epic.Index.Data.Sql.RowMappers;

/// <summary>
/// Builds the rows of a dossier revision that repeats the pins of its predecessor.
/// </summary>
/// <remarks>
/// A row is never changed after it is saved, so a new revision gets new rows. Every property of a row is
/// required, so a copy that leaves one out does not compile. The functions hold no state and are safe
/// from any thread.
/// </remarks>
internal static class DossierRowMapper
{
    /// <summary>
    /// Builds the revision that follows a retained one and keeps its title, description and entry page.
    /// </summary>
    /// <param name="previous">The current revision of the dossier.</param>
    /// <param name="revisionId">The identity of the new revision.</param>
    /// <param name="executiveSummary">The executive summary of the new revision.</param>
    /// <param name="requestHash">The hash of the request that creates the new revision.</param>
    /// <param name="createdAt">The time of the save.</param>
    /// <returns>A new row with the next sequence number.</returns>
    internal static DossierRevisionRow ToSuccessor(DossierRevisionRow previous, Guid revisionId, string executiveSummary,
        string requestHash, DateTimeOffset createdAt) => new()
        {
            RevisionId = revisionId,
            DossierId = previous.DossierId,
            MainRecordingRevisionId = previous.MainRecordingRevisionId,
            Sequence = previous.Sequence + 1,
            Title = previous.Title,
            Description = previous.Description,
            ExecutiveSummary = executiveSummary,
            RequestHash = requestHash,
            CreatedAtUtc = createdAt
        };

    /// <summary>
    /// Repeats the pin of a subpage for another revision of the same dossier.
    /// </summary>
    /// <param name="link">The pin of a retained revision.</param>
    /// <param name="revisionId">The identity of the revision that repeats the pin.</param>
    /// <returns>A new row at the same place, for the same page revision and parent.</returns>
    internal static DossierPageLinkRow ToCopy(DossierPageLinkRow link, Guid revisionId) => new()
    {
        RevisionId = revisionId,
        Position = link.Position,
        DossierId = link.DossierId,
        RecordingRevisionId = link.RecordingRevisionId,
        WhenToRead = link.WhenToRead,
        ParentPageId = link.ParentPageId
    };

    /// <summary>
    /// Repeats the attachment of a document for another revision of the same dossier.
    /// </summary>
    /// <param name="source">The attachment of a retained revision.</param>
    /// <param name="revisionId">The identity of the revision that repeats the attachment.</param>
    /// <returns>A new row for the same document.</returns>
    internal static DossierSourceRow ToCopy(DossierSourceRow source, Guid revisionId) => new()
    {
        RevisionId = revisionId,
        WorkspaceId = source.WorkspaceId,
        IndexKey = source.IndexKey,
        DocumentId = source.DocumentId
    };
}
