using Epic.Index;
using Epic.Index.Data.Sql.RowMappers;
using Epic.Index.Data.Sql.Rows;
using Epic.Index.Domain;
using Microsoft.EntityFrameworkCore;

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
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>One entry per dossier, without page bodies.</returns>
    internal Task<DossierEntry[]> ListHeadsAsync(Guid workspace, string shortKey, CancellationToken cancellationToken)
    {
        IQueryable<DossierRevisionRow> revisions = db.DossierRevisions;

        // A join that starts at the dossier, on purpose. The newest sequence is then known per dossier, and the
        // database seeks the head on dossier and sequence. Written from the revision through its navigation, the
        // subquery depends on the revision itself and the database tests every revision of every dossier.
        return (
            from dossier in db.Dossiers
            join head in revisions on dossier.DossierRowId equals head.DossierRowId
            where dossier.WorkspaceId == workspace && dossier.IndexKey == shortKey
                && head.Sequence == revisions.Where(revision => revision.DossierRowId == dossier.DossierRowId).Max(revision => revision.Sequence)
            orderby head.Title, dossier.DossierId
            select new DossierEntry(dossier.DossierId, head.RevisionId, head.Title, head.Description))
            .ToArrayAsync(cancellationToken);
    }

    /// <summary>
    /// Finds a revision of a dossier in the selected index.
    /// </summary>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="dossierId">The dossier identity.</param>
    /// <param name="revisionId">The saved revision, or null for the current one.</param>
    /// <returns>The revision, or null when the index holds no such dossier revision.</returns>
    internal SavedDossier? Find(Guid workspace, string shortKey, Guid dossierId, Guid? revisionId) =>
        Saved(workspace, shortKey, dossierId, Revisions(workspace, shortKey, dossierId, revisionId).FirstOrDefault());

    /// <summary>
    /// Finds a revision of a dossier in the selected index, for a read operation.
    /// </summary>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="dossierId">The dossier identity.</param>
    /// <param name="revisionId">The saved revision, or null for the current one.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The revision, or null when the index holds no such dossier revision.</returns>
    internal async Task<SavedDossier?> FindAsync(Guid workspace, string shortKey, Guid dossierId, Guid? revisionId,
        CancellationToken cancellationToken) =>
        Saved(workspace, shortKey, dossierId,
            await Revisions(workspace, shortKey, dossierId, revisionId).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// Finds the saved result of a request that repeats a revision identity.
    /// </summary>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="dossierId">The dossier identity.</param>
    /// <param name="revisionId">The revision identity of the request.</param>
    /// <param name="requestHash">The hash of the request.</param>
    /// <param name="conflict">Creates the conflict for an identity that another request used.</param>
    /// <param name="matchesLegacy">Recognizes the same request under a retained older layout.</param>
    /// <returns>The entry the first request got, or null when the revision identity is unused.</returns>
    /// <exception cref="IndexConflictException">The identity was used for a different request, in this workspace.</exception>
    /// <remarks>A repeated identity returns its saved result only for the same request.</remarks>
    internal DossierEntry? FindReplay(Guid workspace, string shortKey, Guid dossierId, Guid revisionId, string requestHash,
        Func<IndexConflictException> conflict, Func<string, bool>? matchesLegacy = null)
    {
        SavedDossier? replay = Find(workspace, shortKey, dossierId, revisionId);
        var reused = replay is null
            ? db.DossierRevisions.Any(row => row.WorkspaceId == workspace && row.RevisionId == revisionId)
            : replay.Revision.RequestHash != requestHash && matchesLegacy?.Invoke(replay.Revision.RequestHash) != true;
        return reused ? throw conflict() : replay?.Entry;
    }

    /// <summary>
    /// Tells whether a dossier identity is in use in this workspace.
    /// </summary>
    /// <param name="workspace">The workspace that owns the identity.</param>
    /// <param name="dossierId">The dossier identity.</param>
    /// <returns>True when a dossier is retained under that identity.</returns>
    internal bool IsDossierUsed(Guid workspace, Guid dossierId) =>
        db.Dossiers.Any(row => row.WorkspaceId == workspace && row.DossierId == dossierId);

    /// <summary>
    /// Stages a new dossier.
    /// </summary>
    /// <param name="dossierId">The identity of the dossier.</param>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <remarks>Call it under the writer lock, after <see cref="IsDossierUsed"/> said the identity is free.</remarks>
    /// <returns>The storage identity that owns later rows and pins.</returns>
    internal Guid AddDossier(Guid dossierId, Guid workspace, string shortKey)
    {
        DossierRow row = DossierRowMapper.ToRow(dossierId, workspace, shortKey);
        db.Dossiers.Add(row);
        return row.DossierRowId;
    }

    /// <summary>
    /// Stages the revision row of an admitted composition.
    /// </summary>
    /// <param name="revision">The admitted composition.</param>
    /// <param name="dossierRowId">The storage identity that owns the revision.</param>
    /// <param name="workspace">The workspace that scopes the caller's revision identity.</param>
    /// <param name="mainPageRevision">The page revision that pins the entry page.</param>
    /// <param name="sequence">The place of the revision among the revisions of its dossier, starting at 1.</param>
    /// <param name="requestHash">The hash of the request that saves the composition.</param>
    /// <returns>The storage identity for the revision's links and sources.</returns>
    internal Guid AddRevision(DossierRevision revision, Guid dossierRowId, Guid workspace, Guid mainPageRevision, int sequence, string requestHash)
    {
        DossierRevisionRow row = DossierRowMapper.ToRevisionRow(revision, dossierRowId, workspace, mainPageRevision, sequence, requestHash);
        db.DossierRevisions.Add(row);
        return row.RevisionRowId;
    }

    /// <summary>
    /// Stages the place of a subpage in a composition.
    /// </summary>
    /// <param name="link">The admitted link with its reading guidance and parent.</param>
    /// <param name="revisionRowId">The storage identity of the composition that pins the subpage.</param>
    /// <param name="dossierRowId">The storage identity of the dossier that owns the composition and the page.</param>
    /// <param name="position">The place of the subpage in the saved order, starting at 0.</param>
    /// <param name="pageRevision">The page revision that pins the subpage.</param>
    internal void AddLink(DossierPageLink link, Guid revisionRowId, Guid dossierRowId, int position, Guid pageRevision) =>
        db.DossierPageLinks.Add(DossierRowMapper.ToLinkRow(link, revisionRowId, dossierRowId, position, pageRevision));

    /// <summary>
    /// Stages the documents a composition attaches.
    /// </summary>
    /// <param name="revisionRowId">The storage identity of the composition that attaches the documents.</param>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="documentIds">Distinct documents of the index.</param>
    internal void AddSources(Guid revisionRowId, Guid workspace, string shortKey, IEnumerable<string> documentIds) =>
        db.DossierSources.AddRange(documentIds.Select(id => DossierRowMapper.ToSourceRow(revisionRowId, workspace, shortKey, id)));

    /// <summary>
    /// Stages a revision that repeats every page link and attached document of its predecessor.
    /// </summary>
    /// <param name="previous">The current revision of the dossier.</param>
    /// <param name="revisionId">The identity of the new revision.</param>
    /// <param name="executiveSummary">The executive summary of the new revision.</param>
    /// <param name="requestHash">The hash of the request that creates the new revision.</param>
    /// <param name="createdAt">The time of the save.</param>
    /// <remarks>Call it under the writer lock. It reads the links and attachments of the predecessor to copy them.</remarks>
    /// <returns>The storage identity for the successor's sources.</returns>
    internal Guid AddSuccessor(DossierRevisionRow previous, Guid revisionId, string executiveSummary, string requestHash,
        DateTimeOffset createdAt)
    {
        DossierRevisionRow row = DossierRowMapper.ToSuccessor(previous, revisionId, executiveSummary, requestHash, createdAt);
        db.DossierRevisions.Add(row);
        db.DossierPageLinks.AddRange(db.DossierPageLinks.Where(link => link.RevisionRowId == previous.RevisionRowId).AsEnumerable()
            .Select(link => DossierRowMapper.ToCopy(link, row.RevisionRowId)));
        db.DossierSources.AddRange(db.DossierSources.Where(source => source.RevisionRowId == previous.RevisionRowId).AsEnumerable()
            .Select(source => DossierRowMapper.ToCopy(source, row.RevisionRowId)));
        return row.RevisionRowId;
    }

    /// <summary>
    /// Reads the revisions at or below a head revision for the activity view, newest first, without page bodies.
    /// </summary>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="head">The current revision of the dossier.</param>
    /// <param name="beforeSequence">An exclusive upper bound, or null to start at the head.</param>
    /// <param name="limit">The largest number of revisions to return.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <returns>The revisions in descending sequence order; empty when the window lies before the first revision.</returns>
    /// <remarks>Three queries serve the whole window, whatever its size.</remarks>
    internal async Task<DossierActivitySnapshot[]> HistoryAsync(Guid workspace, string shortKey, DossierRevisionRow head, int? beforeSequence,
        int limit, CancellationToken cancellationToken)
    {
        var last = beforeSequence is { } before ? Math.Min(head.Sequence, before - 1) : head.Sequence;
        if (last < 1)
        {
            return [];
        }

        var first = Math.Max(1, last - limit + 1);
        Guid dossierRowId = head.DossierRowId;
        IQueryable<DossierRevisionRow> window = db.DossierRevisions
            .Where(revision => revision.DossierRowId == dossierRowId && revision.Sequence >= first && revision.Sequence <= last);

        var revisions = await window
            .OrderByDescending(revision => revision.Sequence)
            .Select(revision => new
            {
                revision.RevisionRowId,
                revision.RevisionId,
                revision.Sequence,
                revision.CreatedAtUtc,
                StorageClass = IndexDbContext.TimestampStorageClass(revision.CreatedAtUtc),
                revision.Title,
                revision.Description,
                revision.ExecutiveSummary,
                MainPage = new { revision.MainPage.RecordingId, revision.MainPage.RecordingRevisionId, revision.MainPage.Title }
            }).ToArrayAsync(cancellationToken).ConfigureAwait(false);
        foreach (var revision in revisions)
        {
            IndexDbContext.RequireTimestampStorage(revision.StorageClass, nullable: true);
        }

        // Reuse the window to read its page links without repeating its sequence bounds.
        ILookup<Guid, DossierLink> subpages = (await (
            from revision in window
            join link in db.DossierPageLinks on revision.RevisionRowId equals link.RevisionRowId
            orderby link.Position
            select new
            {
                link.RevisionRowId,
                link.Page.RecordingId,
                link.Page.RecordingRevisionId,
                link.Page.Title,
                link.WhenToRead,
                link.ParentPageId
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false))
            .ToLookup(row => row.RevisionRowId, row => new DossierLink(row.RecordingId, row.RecordingRevisionId, row.Title,
                row.WhenToRead, row.ParentPageId));

        // Bound the source lookup by the revisions already read. Joining the window lets SQLite enter through
        // the workspace/index index instead and examine attachments outside the requested window.
        Guid[] revisionRowIds = revisions.Select(revision => revision.RevisionRowId).ToArray();
        ILookup<Guid, DossierActivitySource> sources = (await db.DossierSources
            .Where(source => revisionRowIds.Contains(source.RevisionRowId) && source.WorkspaceId == workspace && source.IndexKey == shortKey)
            .OrderBy(source => source.Document.OriginalFileName).ThenBy(source => source.DocumentId)
            .Select(source => new { source.RevisionRowId, source.DocumentId, source.Document.OriginalFileName })
            .ToListAsync(cancellationToken).ConfigureAwait(false))
            .ToLookup(row => row.RevisionRowId, row => new DossierActivitySource(row.DocumentId, row.OriginalFileName));

        return revisions.Select(revision => new DossierActivitySnapshot(revision.RevisionId, revision.Sequence,
            revision.CreatedAtUtc, revision.Title, revision.Description, revision.ExecutiveSummary,
            new DossierActivityPage(revision.MainPage.RecordingId, revision.MainPage.RecordingRevisionId, revision.MainPage.Title),
            subpages[revision.RevisionRowId].ToArray(), sources[revision.RevisionRowId].ToArray())).ToArray();
    }

    // The newest first, so the first row is the current revision when none is selected.
    private IQueryable<RevisionRead> Revisions(Guid workspace, string shortKey, Guid dossierId, Guid? revisionId)
    {
        IQueryable<DossierRevisionRow> revisions = db.DossierRevisions.Where(revision =>
            revision.WorkspaceId == workspace && revision.Dossier.IndexKey == shortKey && revision.Dossier.DossierId == dossierId);
        if (revisionId is { } selected)
        {
            revisions = revisions.Where(revision => revision.RevisionId == selected);
        }

        return revisions.OrderByDescending(revision => revision.Sequence)
            .Select(revision => new RevisionRead(revision, IndexDbContext.TimestampStorageClass(revision.CreatedAtUtc)));
    }

    private SavedDossier? Saved(Guid workspace, string shortKey, Guid dossierId, RevisionRead? saved)
    {
        if (saved is null)
        {
            return null;
        }

        IndexDbContext.RequireTimestampStorage(saved.StorageClass, nullable: true);
        return new(db, documents, workspace, shortKey, dossierId, saved.Revision);
    }

    private sealed record RevisionRead(DossierRevisionRow Revision, string StorageClass);
}
