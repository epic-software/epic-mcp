using Epic.Index;
using Epic.Index.Data.Sql.RowMappers;
using Epic.Index.Data.Sql.Rows;
using Epic.Index.Domain;

namespace Epic.Index.Data.Sql.Stores;

/// <summary>
/// Finds the saved revisions of dossiers and stages new ones with their page links and attached documents.
/// </summary>
/// <remarks>Bound to the context of one operation. Not safe for concurrent use.</remarks>
/// <param name="db">The operation-owned context.</param>
/// <param name="documents">Reads the bytes of the documents a revision attaches.</param>
internal sealed class DossierRevisionStore(IndexDbContext db, DocumentStore documents)
{
    /// <summary>
    /// Lists the current revision of every dossier of an index, by title.
    /// </summary>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <returns>One entry per dossier, without page bodies.</returns>
    internal DossierEntry[] ListHeads(Guid workspace, string shortKey)
    {
        IQueryable<DossierRevisionRow> revisions = db.DossierRevisions;

        // A join that starts at the dossier, on purpose. The newest sequence is then known per dossier, and the
        // database seeks the head on dossier and sequence. Written from the revision through its navigation, the
        // subquery depends on the revision itself and the database tests every revision of every dossier.
        return (
            from dossier in db.Dossiers
            join head in revisions on dossier.DossierId equals head.DossierId
            where dossier.WorkspaceId == workspace && dossier.IndexKey == shortKey
                && head.Sequence == revisions.Where(revision => revision.DossierId == dossier.DossierId).Max(revision => revision.Sequence)
            orderby head.Title, dossier.DossierId
            select new DossierEntry(head.DossierId, head.RevisionId, head.Title, head.Description))
            .ToArray();
    }

    /// <summary>
    /// Finds a revision of a dossier in the selected index.
    /// </summary>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="dossierId">The dossier identity.</param>
    /// <param name="revisionId">The saved revision, or null for the current one.</param>
    /// <returns>The revision, or null when the index holds no such dossier revision.</returns>
    internal SavedDossier? Find(Guid workspace, string shortKey, Guid dossierId, Guid? revisionId)
    {
        IQueryable<DossierRevisionRow> revisions = db.DossierRevisions.Where(revision =>
            revision.Dossier.WorkspaceId == workspace && revision.Dossier.IndexKey == shortKey && revision.DossierId == dossierId);
        if (revisionId is { } selected)
        {
            revisions = revisions.Where(revision => revision.RevisionId == selected);
        }

        DossierRevisionRow? saved = revisions.OrderByDescending(revision => revision.Sequence).FirstOrDefault();
        return saved is null ? null : new(db, documents, workspace, shortKey, saved);
    }

    /// <summary>
    /// Finds the saved result of a request that repeats a revision identity.
    /// </summary>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="dossierId">The dossier identity.</param>
    /// <param name="revisionId">The revision identity of the request.</param>
    /// <param name="requestHash">The hash of the request.</param>
    /// <param name="conflict">The caller-readable message for an identity that another request used.</param>
    /// <returns>The entry the first request got, or null when the revision identity is unused.</returns>
    /// <exception cref="IndexConflictException">The identity was used for a different request, in this dossier or another.</exception>
    /// <remarks>A repeated identity returns its saved result only for the same request.</remarks>
    internal DossierEntry? FindReplay(Guid workspace, string shortKey, Guid dossierId, Guid revisionId, string requestHash, string conflict)
    {
        SavedDossier? replay = Find(workspace, shortKey, dossierId, revisionId);
        var reused = replay is null
            ? db.DossierRevisions.Any(row => row.RevisionId == revisionId)
            : replay.Revision.RequestHash != requestHash;
        return reused ? throw new IndexConflictException(conflict) : replay?.Entry;
    }

    /// <summary>
    /// Tells whether a dossier identity is in use, in any index.
    /// </summary>
    /// <param name="dossierId">The dossier identity.</param>
    /// <returns>True when a dossier is retained under that identity.</returns>
    internal bool IsDossierUsed(Guid dossierId) => db.Dossiers.Any(row => row.DossierId == dossierId);

    /// <summary>
    /// Stages a new dossier.
    /// </summary>
    /// <param name="dossierId">The identity of the dossier.</param>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <remarks>Call it under the writer lock, after <see cref="IsDossierUsed"/> said the identity is free.</remarks>
    internal void AddDossier(Guid dossierId, Guid workspace, string shortKey) =>
        db.Dossiers.Add(DossierRowMapper.ToRow(dossierId, workspace, shortKey));

    /// <summary>
    /// Stages the revision row of an admitted composition.
    /// </summary>
    /// <param name="revision">The admitted composition.</param>
    /// <param name="mainPageRevision">The page revision that pins the entry page.</param>
    /// <param name="sequence">The place of the revision among the revisions of its dossier, starting at 1.</param>
    /// <param name="requestHash">The hash of the request that saves the composition.</param>
    internal void AddRevision(DossierRevision revision, Guid mainPageRevision, int sequence, string requestHash) =>
        db.DossierRevisions.Add(DossierRowMapper.ToRevisionRow(revision, mainPageRevision, sequence, requestHash));

    /// <summary>
    /// Stages the place of a subpage in a composition.
    /// </summary>
    /// <param name="link">The admitted link with its reading guidance and parent.</param>
    /// <param name="revisionId">The composition that pins the subpage.</param>
    /// <param name="dossier">The dossier that owns the composition and the page.</param>
    /// <param name="position">The place of the subpage in the saved order, starting at 0.</param>
    /// <param name="pageRevision">The page revision that pins the subpage.</param>
    internal void AddLink(DossierPageLink link, Guid revisionId, Guid dossier, int position, Guid pageRevision) =>
        db.DossierPageLinks.Add(DossierRowMapper.ToLinkRow(link, revisionId, dossier, position, pageRevision));

    /// <summary>
    /// Stages the documents a composition attaches.
    /// </summary>
    /// <param name="revisionId">The composition that attaches the documents.</param>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="documentIds">Distinct documents of the index.</param>
    internal void AddSources(Guid revisionId, Guid workspace, string shortKey, IEnumerable<string> documentIds) =>
        db.DossierSources.AddRange(documentIds.Select(id => DossierRowMapper.ToSourceRow(revisionId, workspace, shortKey, id)));

    /// <summary>
    /// Stages a revision that repeats every page link and attached document of its predecessor.
    /// </summary>
    /// <param name="previous">The current revision of the dossier.</param>
    /// <param name="revisionId">The identity of the new revision.</param>
    /// <param name="executiveSummary">The executive summary of the new revision.</param>
    /// <param name="requestHash">The hash of the request that creates the new revision.</param>
    /// <param name="createdAt">The time of the save.</param>
    /// <remarks>Call it under the writer lock. It reads the links and attachments of the predecessor to copy them.</remarks>
    internal void AddSuccessor(DossierRevisionRow previous, Guid revisionId, string executiveSummary, string requestHash,
        DateTimeOffset createdAt)
    {
        db.DossierRevisions.Add(DossierRowMapper.ToSuccessor(previous, revisionId, executiveSummary, requestHash, createdAt));
        db.DossierPageLinks.AddRange(db.DossierPageLinks.Where(link => link.RevisionId == previous.RevisionId).AsEnumerable()
            .Select(link => DossierRowMapper.ToCopy(link, revisionId)));
        db.DossierSources.AddRange(db.DossierSources.Where(source => source.RevisionId == previous.RevisionId).AsEnumerable()
            .Select(source => DossierRowMapper.ToCopy(source, revisionId)));
    }

    /// <summary>
    /// Reads the revisions at or below a head revision for the activity view, newest first, without page bodies.
    /// </summary>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="head">The current revision of the dossier.</param>
    /// <param name="beforeSequence">An exclusive upper bound, or null to start at the head.</param>
    /// <param name="limit">The largest number of revisions to return.</param>
    /// <returns>The revisions in descending sequence order; empty when the window lies before the first revision.</returns>
    /// <remarks>Three queries serve the whole window, whatever its size.</remarks>
    internal DossierActivitySnapshot[] History(Guid workspace, string shortKey, DossierRevisionRow head, int? beforeSequence, int limit)
    {
        var last = beforeSequence is { } before ? Math.Min(head.Sequence, before - 1) : head.Sequence;
        if (last < 1)
        {
            return [];
        }

        var first = Math.Max(1, last - limit + 1);
        Guid dossier = head.DossierId;
        IQueryable<DossierRevisionRow> window = db.DossierRevisions
            .Where(revision => revision.DossierId == dossier && revision.Sequence >= first && revision.Sequence <= last);

        var revisions = window
            .OrderByDescending(revision => revision.Sequence)
            .Select(revision => new
            {
                revision.RevisionId,
                revision.Sequence,
                revision.CreatedAtUtc,
                revision.Title,
                revision.Description,
                revision.ExecutiveSummary,
                MainPage = new { revision.MainPage.RecordingId, revision.MainPage.RecordingRevisionId, revision.MainPage.Title }
            }).ToArray();

        // Reuse the window to read its page links without repeating its sequence bounds.
        ILookup<Guid, DossierLink> subpages = (
            from revision in window
            join link in db.DossierPageLinks on revision.RevisionId equals link.RevisionId
            orderby link.Position
            select new
            {
                link.RevisionId,
                link.Page.RecordingId,
                link.Page.RecordingRevisionId,
                link.Page.Title,
                link.WhenToRead,
                link.ParentPageId
            })
            .AsEnumerable()
            .ToLookup(row => row.RevisionId, row => new DossierLink(row.RecordingId, row.RecordingRevisionId, row.Title,
                row.WhenToRead, row.ParentPageId));

        // Bound the source lookup by the revisions already read. Joining the window lets SQLite enter through
        // the workspace/index index instead and examine attachments outside the requested window.
        Guid[] revisionIds = revisions.Select(revision => revision.RevisionId).ToArray();
        ILookup<Guid, DossierActivitySource> sources = db.DossierSources
            .Where(source => revisionIds.Contains(source.RevisionId) && source.WorkspaceId == workspace && source.IndexKey == shortKey)
            .OrderBy(source => source.Document.OriginalFileName).ThenBy(source => source.DocumentId)
            .Select(source => new { source.RevisionId, source.DocumentId, source.Document.OriginalFileName })
            .AsEnumerable()
            .ToLookup(row => row.RevisionId, row => new DossierActivitySource(row.DocumentId, row.OriginalFileName));

        return revisions.Select(revision => new DossierActivitySnapshot(revision.RevisionId, revision.Sequence,
            revision.CreatedAtUtc, revision.Title, revision.Description, revision.ExecutiveSummary,
            new DossierActivityPage(revision.MainPage.RecordingId, revision.MainPage.RecordingRevisionId, revision.MainPage.Title),
            subpages[revision.RevisionId].ToArray(), sources[revision.RevisionId].ToArray())).ToArray();
    }
}
