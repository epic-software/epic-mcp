using System.Text.Json;
using Epic.Index;
using Epic.Index.Domain;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Reads one saved dossier revision through the pages, statements and sources it pins.
/// </summary>
/// <remarks>
/// An instance belongs to one operation and reads inside its transaction. Every query is scoped to the
/// dossier and its index, so a stored pin cannot reach another subject.
/// </remarks>
internal sealed class SavedDossier
{
    private readonly IndexDbContext _db;
    private readonly string _workspace;
    private readonly string _shortKey;
    private readonly string _dossier;
    private readonly string _revision;
    private readonly string _mainPage;

    private SavedDossier(IndexDbContext db, string workspace, string shortKey, DossierRevisionRow revision)
    {
        _db = db;
        _workspace = workspace;
        _shortKey = shortKey;
        _dossier = revision.DossierId;
        _revision = revision.RevisionId;
        _mainPage = revision.MainRecordingRevisionId;
        Revision = revision;
    }

    /// <summary>
    /// The retained row of this revision, including its sequence, replay hash and summary.
    /// </summary>
    internal DossierRevisionRow Revision { get; }

    /// <summary>
    /// The identity and metadata of this revision as callers see it.
    /// </summary>
    internal DossierEntry Entry => new(Guid.Parse(_dossier), Guid.Parse(_revision), Revision.Title, Revision.Description);

    /// <summary>
    /// Finds a revision of a dossier in the selected index.
    /// </summary>
    /// <param name="db">The context of the operation.</param>
    /// <param name="workspace">The stored workspace key.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="dossierId">The dossier identity.</param>
    /// <param name="revisionId">The saved revision, or null for the current one.</param>
    /// <returns>The revision, or null when the index holds no such dossier revision.</returns>
    internal static SavedDossier? Find(IndexDbContext db, string workspace, string shortKey, Guid dossierId, Guid? revisionId)
    {
        var dossier = dossierId.ToString("D");
        IQueryable<DossierRevisionRow> revisions =
            from owner in db.Set<DossierRow>()
            join revision in db.Set<DossierRevisionRow>() on owner.DossierId equals revision.DossierId
            where owner.WorkspaceId == workspace && owner.IndexKey == shortKey && owner.DossierId == dossier
            select revision;
        if (revisionId is { } selected)
        {
            var id = selected.ToString("D");
            revisions = revisions.Where(revision => revision.RevisionId == id);
        }

        DossierRevisionRow? saved = revisions.OrderByDescending(revision => revision.Sequence).FirstOrDefault();
        return saved is null ? null : new(db, workspace, shortKey, saved);
    }

    /// <summary>
    /// Reads the entry page pinned by this revision.
    /// </summary>
    /// <returns>The page with its unexpanded Markdown and statement placements.</returns>
    internal DossierPageSnapshot MainPage() =>
        Snapshot(Pages().SingleOrDefault(page => page.RecordingRevisionId == _mainPage));

    /// <summary>
    /// Reads one page at the revision this dossier revision pins, whether it is the entry page or a subpage.
    /// </summary>
    /// <param name="pageId">The page identity, independent of its revisions.</param>
    /// <returns>The page with its unexpanded Markdown and statement placements.</returns>
    /// <exception cref="ArgumentException">This revision does not pin the page.</exception>
    internal DossierPageSnapshot Page(Guid pageId)
    {
        var id = pageId.ToString("D");
        return Snapshot(Pages().SingleOrDefault(page => page.RecordingId == id
            && (page.RecordingRevisionId == _mainPage || _db.Set<DossierPageLinkRow>().Any(link =>
                link.RevisionId == _revision && link.RecordingRevisionId == page.RecordingRevisionId))));
    }

    /// <summary>
    /// Lists the navigation map in saved order without loading page bodies.
    /// </summary>
    /// <returns>One link per subpage. A page of only whitespace and no statement placements has no content.</returns>
    /// <remarks>The database decides whether a page has content, so a long page costs one flag instead of its Markdown.</remarks>
    internal DossierLink[] Links() => (
        from link in _db.Set<DossierPageLinkRow>()
        join page in _db.Set<DossierRecordingRevisionRow>()
            on new { link.DossierId, link.RecordingRevisionId } equals new { page.DossierId, page.RecordingRevisionId }
        where link.RevisionId == _revision
        orderby link.Position
        select new
        {
            page.RecordingId,
            page.RecordingRevisionId,
            page.Title,
            link.WhenToRead,
            link.ParentPageId,
            HasContent = page.Markdown.Trim('\t', '\n', '\r', ' ') != "" || page.Embeds != "[]"
        })
        .AsEnumerable()
        .Select(row => new DossierLink(Guid.Parse(row.RecordingId), Guid.Parse(row.RecordingRevisionId), row.Title,
            row.WhenToRead, RowId.Parse(row.ParentPageId), row.HasContent))
        .ToArray();

    /// <summary>
    /// Reads every subpage with its body and its place in the navigation map, in saved order.
    /// </summary>
    internal (DossierPageSnapshot Page, string WhenToRead, Guid? ParentPageId)[] Subpages() => (
        from link in _db.Set<DossierPageLinkRow>()
        join page in _db.Set<DossierRecordingRevisionRow>()
            on new { link.DossierId, link.RecordingRevisionId } equals new { page.DossierId, page.RecordingRevisionId }
        where link.RevisionId == _revision
        orderby link.Position
        select new { Page = page, link.WhenToRead, link.ParentPageId })
        .AsEnumerable()
        .Select(row => (Snapshot(row.Page), row.WhenToRead, RowId.Parse(row.ParentPageId)))
        .ToArray();

    /// <summary>
    /// Lists the uploads attached to this revision, ordered by filename.
    /// </summary>
    internal DossierSource[] Sources() => (
        from source in AttachedSources()
        join document in _db.Set<IndexDocumentRow>()
            on new { source.WorkspaceId, source.IndexKey, source.DocumentId }
            equals new { document.WorkspaceId, document.IndexKey, document.DocumentId }
        orderby document.OriginalFileName, document.DocumentId
        select new DossierSource(document.DocumentId, document.OriginalFileName, document.Size, document.Digest))
        .ToArray();

    /// <summary>
    /// Reads the verified bytes of an upload, only when this revision attaches it.
    /// </summary>
    /// <param name="documentId">The document identity within the index.</param>
    /// <returns>The original bytes, verified against the retained size and digest.</returns>
    /// <exception cref="ArgumentException">This revision does not attach the document.</exception>
    /// <exception cref="IndexStorageException">The stored bytes no longer match the upload.</exception>
    internal byte[] Source(DocumentId documentId)
    {
        var id = documentId.Value;
        return AttachedSources().Any(source => source.DocumentId == id)
            ? StoredMarkdown.Read(_db, _workspace, _shortKey, id)
            : throw new ArgumentException("This source is unavailable in the saved dossier revision.");
    }

    /// <summary>
    /// Reads the statement revisions embedded by the given pages in one query, in first-use order.
    /// </summary>
    /// <param name="pages">Pages of this revision.</param>
    /// <returns>Each embedded statement revision once; empty when no page embeds a statement.</returns>
    /// <exception cref="IndexStorageException">A page embeds a statement revision the dossier does not retain.</exception>
    internal DossierStatementDraft[] Statements(IEnumerable<DossierPageSnapshot> pages)
    {
        string[] revisionIds = pages.SelectMany(page => page.Embeds)
            .Select(embed => embed.StatementRevisionId.ToString("D")).Distinct(StringComparer.Ordinal).ToArray();
        if (revisionIds.Length == 0)
        {
            return [];
        }

        var statements = _db.Set<DossierStatementRevisionRow>()
            .Where(statement => statement.DossierId == _dossier && revisionIds.Contains(statement.StatementRevisionId))
            .ToDictionary(statement => statement.StatementRevisionId, StringComparer.Ordinal);
        return revisionIds.Select(id => statements.TryGetValue(id, out DossierStatementRevisionRow? statement)
            ? new DossierStatementDraft(Guid.Parse(statement.StatementId), Guid.Parse(statement.StatementRevisionId), statement.Markdown,
                JsonSerializer.Deserialize<SourceReferenceDraft[]>(statement.Sources, JsonSerializerOptions.Web)!)
            : throw new IndexStorageException("The saved dossier refers to a missing statement revision.")).ToArray();
    }

    /// <summary>
    /// Reads this revision and its predecessors for the activity view, newest first.
    /// </summary>
    /// <param name="beforeSequence">An exclusive upper bound, or null to start at this revision.</param>
    /// <param name="limit">The largest number of revisions to return.</param>
    internal DossierActivitySnapshot[] History(int? beforeSequence, int limit) =>
        DossierHistory.Read(_db, _workspace, _shortKey, Revision, beforeSequence, limit);

    private IQueryable<DossierRecordingRevisionRow> Pages() =>
        _db.Set<DossierRecordingRevisionRow>().Where(page => page.DossierId == _dossier);

    private IQueryable<DossierSourceRow> AttachedSources() => _db.Set<DossierSourceRow>()
        .Where(source => source.RevisionId == _revision && source.WorkspaceId == _workspace && source.IndexKey == _shortKey);

    private static DossierPageSnapshot Snapshot(DossierRecordingRevisionRow? page) => page is null
        ? throw new ArgumentException("This page is unavailable in the saved dossier revision.")
        : new(Guid.Parse(page.RecordingId), Guid.Parse(page.RecordingRevisionId), page.Title, page.Markdown,
            JsonSerializer.Deserialize<DossierEmbedDraft[]>(page.Embeds, JsonSerializerOptions.Web)!);
}

/// <summary>
/// Converts the optional text identities the Index tables store.
/// </summary>
internal static class RowId
{
    /// <summary>
    /// Parses a stored identity, keeping null for an absent one.
    /// </summary>
    internal static Guid? Parse(string? id) => id is null ? null : Guid.Parse(id);
}
