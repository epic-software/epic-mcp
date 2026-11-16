using Epic.Index;
using Epic.Index.Data.Sql.Rows;
using Epic.Index.Data.Sql.StoredFormats;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Reads a window of saved revisions with their pins, without loading page bodies.
/// </summary>
internal static class DossierHistory
{
    /// <summary>
    /// Reads the revisions at or below a head revision, newest first.
    /// </summary>
    /// <param name="db">The context of the operation.</param>
    /// <param name="workspace">The stored workspace key.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="head">The current revision of the dossier.</param>
    /// <param name="beforeSequence">An exclusive upper bound, or null to start at the head.</param>
    /// <param name="limit">The largest number of revisions to return.</param>
    /// <returns>The revisions in descending sequence order; empty when the window lies before the first revision.</returns>
    /// <remarks>Three queries serve the whole window, whatever its size.</remarks>
    internal static DossierActivitySnapshot[] Read(IndexDbContext db, string workspace, string shortKey,
        DossierRevisionRow head, int? beforeSequence, int limit)
    {
        var last = beforeSequence is { } before ? Math.Min(head.Sequence, before - 1) : head.Sequence;
        if (last < 1)
        {
            return [];
        }

        var first = Math.Max(1, last - limit + 1);
        var dossier = head.DossierId;
        IQueryable<DossierRevisionRow> window = db.DossierRevisions
            .Where(revision => revision.DossierId == dossier && revision.Sequence >= first && revision.Sequence <= last);

        var revisions = (
            from revision in window
            join page in db.DossierRecordingRevisions
                on new { revision.DossierId, RecordingRevisionId = revision.MainRecordingRevisionId }
                equals new { page.DossierId, page.RecordingRevisionId }
            orderby revision.Sequence descending
            select new
            {
                revision.RevisionId,
                revision.Sequence,
                revision.CreatedAtUtc,
                revision.Title,
                revision.Description,
                revision.ExecutiveSummary,
                MainPage = new { page.RecordingId, page.RecordingRevisionId, page.Title }
            }).ToArray();

        ILookup<string, DossierLink> subpages = (
            from revision in window
            join link in db.DossierPageLinks on revision.RevisionId equals link.RevisionId
            join page in db.DossierRecordingRevisions
                on new { link.DossierId, link.RecordingRevisionId } equals new { page.DossierId, page.RecordingRevisionId }
            orderby link.Position
            select new { link.RevisionId, page.RecordingId, page.RecordingRevisionId, page.Title, link.WhenToRead, link.ParentPageId })
            .AsEnumerable()
            .ToLookup(row => row.RevisionId, row => new DossierLink(StoredId.Read(row.RecordingId),
                StoredId.Read(row.RecordingRevisionId), row.Title, row.WhenToRead, StoredId.ReadOptional(row.ParentPageId)));

        ILookup<string, DossierActivitySource> sources = (
            from revision in window
            join source in db.DossierSources on revision.RevisionId equals source.RevisionId
            join document in db.IndexDocuments
                on new { source.WorkspaceId, source.IndexKey, source.DocumentId }
                equals new { document.WorkspaceId, document.IndexKey, document.DocumentId }
            where source.WorkspaceId == workspace && source.IndexKey == shortKey
            orderby document.OriginalFileName, document.DocumentId
            select new { source.RevisionId, document.DocumentId, document.OriginalFileName })
            .AsEnumerable()
            .ToLookup(row => row.RevisionId, row => new DossierActivitySource(row.DocumentId, row.OriginalFileName));

        return revisions.Select(revision => new DossierActivitySnapshot(StoredId.Read(revision.RevisionId), revision.Sequence,
            revision.CreatedAtUtc, revision.Title, revision.Description, revision.ExecutiveSummary,
            new DossierActivityPage(StoredId.Read(revision.MainPage.RecordingId), StoredId.Read(revision.MainPage.RecordingRevisionId),
                revision.MainPage.Title),
            subpages[revision.RevisionId].ToArray(), sources[revision.RevisionId].ToArray())).ToArray();
    }
}
