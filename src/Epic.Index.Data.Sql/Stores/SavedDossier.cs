using Epic.Index;
using Epic.Index.Data.Sql.RowMappers;
using Epic.Index.Data.Sql.Rows;
using Epic.Index.Data.Sql.StoredFormats;
using Epic.Index.Domain;
using Epic.Primitives;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.Sql.Stores;

/// <summary>
/// Reads one saved dossier revision through the pages, statements and sources it pins.
/// </summary>
/// <remarks>
/// <see cref="DossierRevisionStore"/> creates it. An instance belongs to one operation and reads inside its
/// transaction. Every query is scoped to the dossier and its index, so a stored pin cannot reach another
/// subject. Not safe for concurrent use.
/// </remarks>
internal sealed class SavedDossier
{
    private readonly IndexDbContext _db;
    private readonly DocumentStore _documents;
    private readonly Guid _workspace;
    private readonly string _shortKey;
    private readonly Guid _dossierRowId;
    private readonly Guid _revisionRowId;
    private readonly Guid _mainPage;

    /// <summary>
    /// Binds the reads to one retained revision.
    /// </summary>
    /// <param name="db">The operation-owned context.</param>
    /// <param name="documents">Reads the bytes of an attached document.</param>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="dossierId">The caller's dossier identity.</param>
    /// <param name="revision">The retained row of the revision.</param>
    internal SavedDossier(IndexDbContext db, DocumentStore documents, Guid workspace, string shortKey, Guid dossierId, DossierRevisionRow revision)
    {
        _db = db;
        _documents = documents;
        _workspace = workspace;
        _shortKey = shortKey;
        _dossierRowId = revision.DossierRowId;
        _revisionRowId = revision.RevisionRowId;
        _mainPage = revision.MainRecordingRevisionId;
        Revision = revision;
        Entry = DossierRowMapper.ToEntry(dossierId, revision);
    }

    /// <summary>
    /// The retained row of this revision, including its sequence, replay hash and summary.
    /// </summary>
    internal DossierRevisionRow Revision { get; }

    /// <summary>
    /// The identity and metadata of this revision as callers see it.
    /// </summary>
    internal DossierEntry Entry { get; }

    /// <summary>
    /// Reads the entry page pinned by this revision.
    /// </summary>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The page with its unexpanded Markdown and statement placements.</returns>
    internal Task<DossierPageSnapshot> MainPageAsync(CancellationToken cancellationToken) =>
        ReadPageAsync(Pages().Where(page => page.RecordingRevisionId == _mainPage), cancellationToken);

    /// <summary>
    /// Reads one page at the revision this dossier revision pins, whether it is the entry page or a subpage.
    /// </summary>
    /// <param name="pageId">The page identity, independent of its revisions.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The page with its unexpanded Markdown and statement placements.</returns>
    /// <exception cref="InputRuleException">This revision does not pin the page.</exception>
    internal Task<DossierPageSnapshot> PageAsync(Guid pageId, CancellationToken cancellationToken) =>
        ReadPageAsync(Pages().Where(page => page.RecordingId == pageId
            && (page.RecordingRevisionId == _mainPage || _db.DossierPageLinks.Any(link =>
                link.RevisionRowId == _revisionRowId && link.RecordingRevisionId == page.RecordingRevisionId))), cancellationToken);

    /// <summary>
    /// Lists the navigation map in saved order without loading page bodies.
    /// </summary>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>One link per subpage. A page of only whitespace and no statement placements has no content.</returns>
    /// <remarks>The database reduces Markdown to a flag. For a page without Markdown, read its stored placements.</remarks>
    internal async Task<DossierLink[]> LinksAsync(CancellationToken cancellationToken) => (await _db.DossierPageLinks
        .Where(link => link.RevisionRowId == _revisionRowId)
        .OrderBy(link => link.Position)
        .Select(link => new
        {
            link.Page.RecordingId,
            link.Page.RecordingRevisionId,
            link.Page.Title,
            link.WhenToRead,
            link.ParentPageId,
            HasMarkdown = link.Page.Markdown.Trim('\t', '\n', '\r', ' ') != "",
            link.Page.Embeds
        })
        .ToListAsync(cancellationToken).ConfigureAwait(false))
        .Select(row => new DossierLink(row.RecordingId, row.RecordingRevisionId, row.Title, row.WhenToRead, row.ParentPageId,
            row.HasMarkdown || HasEmbeds(row.Embeds)))
        .ToArray();

    /// <summary>
    /// Reads every subpage with its body and its place in the navigation map, in saved order.
    /// </summary>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>One entry per subpage, with its reading guidance and its parent.</returns>
    internal async Task<(DossierPageSnapshot Page, string WhenToRead, Guid? ParentPageId)[]> SubpagesAsync(CancellationToken cancellationToken) =>
        (await _db.DossierPageLinks
            .Where(link => link.RevisionRowId == _revisionRowId)
            .OrderBy(link => link.Position)
            .Select(link => new
            {
                link.Page,
                link.WhenToRead,
                link.ParentPageId,
                StorageClass = IndexDbContext.TimestampStorageClass(link.Page.CreatedAtUtc)
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false))
        .Select(row =>
        {
            IndexDbContext.RequireTimestampStorage(row.StorageClass);
            return (PageRowMapper.ToSnapshot(row.Page), row.WhenToRead, row.ParentPageId);
        })
        .ToArray();

    /// <summary>
    /// Lists the uploads attached to this revision, ordered by filename.
    /// </summary>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>One entry per attached document, with its byte count and digest.</returns>
    internal Task<DossierSource[]> SourcesAsync(CancellationToken cancellationToken) => AttachedSources()
        .OrderBy(source => source.Document.OriginalFileName).ThenBy(source => source.DocumentId)
        .Select(source => new DossierSource(source.DocumentId, source.Document.OriginalFileName, source.Document.Size,
            source.Document.Digest))
        .ToArrayAsync(cancellationToken);

    /// <summary>
    /// Reads the verified bytes of an upload, only when this revision attaches it.
    /// </summary>
    /// <param name="documentId">The document identity within the index.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <returns>The original bytes, verified against the retained size and digest.</returns>
    /// <exception cref="InputRuleException">This revision does not attach the document.</exception>
    /// <exception cref="IndexStorageException">The stored bytes no longer match the upload.</exception>
    internal async Task<byte[]> SourceAsync(DocumentId documentId, CancellationToken cancellationToken)
    {
        var id = documentId.Value;
        return await AttachedSources().AnyAsync(source => source.DocumentId == id, cancellationToken).ConfigureAwait(false)
            ? await _documents.ReadAsync(_workspace, _shortKey, id, cancellationToken).ConfigureAwait(false)
            : throw new InputRuleException("This source is unavailable in the saved dossier revision.");
    }

    /// <summary>
    /// Reads the statement revisions embedded by the given pages in one query, in first-use order.
    /// </summary>
    /// <param name="pages">Pages of this revision.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>Each embedded statement revision once; empty when no page embeds a statement.</returns>
    /// <exception cref="IndexStorageException">A page embeds a statement revision the dossier does not retain.</exception>
    internal async Task<DossierStatementDraft[]> StatementsAsync(IEnumerable<DossierPageSnapshot> pages, CancellationToken cancellationToken)
    {
        Guid[] revisionIds = pages.SelectMany(page => page.Embeds).Select(embed => embed.StatementRevisionId).Distinct().ToArray();
        if (revisionIds.Length == 0)
        {
            return [];
        }

        Dictionary<Guid, DossierStatementRevisionRow> statements = await _db.DossierStatementRevisions
            .Where(statement => statement.DossierRowId == _dossierRowId && revisionIds.Contains(statement.StatementRevisionId))
            .Select(statement => new { Statement = statement, StorageClass = IndexDbContext.TimestampStorageClass(statement.CreatedAtUtc) })
            .ToDictionaryAsync(row => row.Statement.StatementRevisionId, row =>
            {
                IndexDbContext.RequireTimestampStorage(row.StorageClass);
                return row.Statement;
            }, cancellationToken).ConfigureAwait(false);
        return revisionIds.Select(id => statements.TryGetValue(id, out DossierStatementRevisionRow? statement)
            ? StatementRowMapper.ToDraft(statement)
            : throw new IndexStorageException("The saved dossier refers to a missing statement revision.")).ToArray();
    }

    private static bool HasEmbeds(string json) =>
        json != StoredDocuments.EmptyList && StoredDocuments.ReadList<DossierEmbedDraft>(json).Length != 0;

    private IQueryable<DossierRecordingRevisionRow> Pages() =>
        _db.DossierRecordingRevisions.Where(page => page.DossierRowId == _dossierRowId);

    private static async Task<DossierPageSnapshot> ReadPageAsync(IQueryable<DossierRecordingRevisionRow> pages, CancellationToken cancellationToken)
    {
        var row = await pages.Select(page => new { Page = page, StorageClass = IndexDbContext.TimestampStorageClass(page.CreatedAtUtc) })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new InputRuleException("This page is unavailable in the saved dossier revision.");
        IndexDbContext.RequireTimestampStorage(row.StorageClass);
        return PageRowMapper.ToSnapshot(row.Page);
    }

    private IQueryable<DossierSourceRow> AttachedSources() => _db.DossierSources
        .Where(source => source.RevisionRowId == _revisionRowId && source.WorkspaceId == _workspace && source.IndexKey == _shortKey);

}
