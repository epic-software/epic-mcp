using Epic.Index;
using Epic.Index.Data.Sql.RowMappers;
using Epic.Index.Data.Sql.Rows;
using Epic.Index.Data.Sql.StoredFormats;
using Epic.Index.Domain;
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
        ReadPageAsync(MainPage(), cancellationToken);

    /// <summary>
    /// Reads the pinned composition under the synchronous writer lock before checking an attachment.
    /// </summary>
    internal (DossierDraft Draft, DossierSource[] Sources) DraftForSave(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DossierPageSnapshot main = ReadPage(PageRows(MainPage()).SingleOrDefault());
        (DossierPageSnapshot Page, string WhenToRead, Guid? ParentPageId)[] subpages = SubpageRows().AsEnumerable()
            .Select(ToSubpage).ToArray();
        DossierSource[] sources = SourceRecords().ToArray();
        Guid[] revisionIds = StatementIds([main, .. subpages.Select(static subpage => subpage.Page)]);
        DossierStatementDraft[] statements = revisionIds.Length == 0 ? [] : DraftStatements(revisionIds, StatementRows(revisionIds)
            .ToDictionary(static row => row.Statement.StatementRevisionId, ValidStatement));
        return (DraftOf(main, subpages, sources, statements), sources);
    }

    /// <summary>
    /// Reads the complete editable composition from this revision's pins.
    /// </summary>
    internal async Task<DossierDraft> EditAsync(CancellationToken cancellationToken)
    {
        DossierPageSnapshot main = await MainPageAsync(cancellationToken).ConfigureAwait(false);
        (DossierPageSnapshot Page, string WhenToRead, Guid? ParentPageId)[] subpages = await SubpagesAsync(cancellationToken).ConfigureAwait(false);
        DossierSource[] sources = await SourcesAsync(cancellationToken).ConfigureAwait(false);
        DossierStatementDraft[] statements = await StatementsAsync([main, .. subpages.Select(static subpage => subpage.Page)],
            cancellationToken).ConfigureAwait(false);
        return DraftOf(main, subpages, sources, statements);
    }

    /// <summary>
    /// Reads one page at the revision this dossier revision pins, whether it is the entry page or a subpage.
    /// </summary>
    /// <param name="pageId">The page identity, independent of its revisions.</param>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>The page with its unexpanded Markdown and statement placements.</returns>
    /// <exception cref="IndexNotFoundException">This revision does not pin the page.</exception>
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
    private async Task<(DossierPageSnapshot Page, string WhenToRead, Guid? ParentPageId)[]> SubpagesAsync(CancellationToken cancellationToken) =>
        [.. (await SubpageRows().ToListAsync(cancellationToken).ConfigureAwait(false)).Select(ToSubpage)];

    /// <summary>
    /// Lists the uploads attached to this revision, ordered by filename.
    /// </summary>
    /// <param name="cancellationToken">Cancels the query.</param>
    /// <returns>One entry per attached document, with its byte count and digest.</returns>
    internal Task<DossierSource[]> SourcesAsync(CancellationToken cancellationToken) =>
        SourceRecords().ToArrayAsync(cancellationToken);

    /// <summary>
    /// Reads the verified bytes of an upload, only when this revision attaches it.
    /// </summary>
    /// <param name="documentId">The document identity within the index.</param>
    /// <param name="cancellationToken">Cancels the queries.</param>
    /// <returns>The original bytes, verified against the retained size and digest.</returns>
    /// <exception cref="IndexNotFoundException">This revision does not attach the document.</exception>
    /// <exception cref="IndexStorageException">The stored bytes no longer match the upload.</exception>
    internal async Task<byte[]> SourceAsync(DocumentId documentId, CancellationToken cancellationToken)
    {
        var id = documentId.Value;
        return await AttachedSources().AnyAsync(source => source.DocumentId == id, cancellationToken).ConfigureAwait(false)
            ? await _documents.ReadAsync(_workspace, _shortKey, id, cancellationToken).ConfigureAwait(false)
            : throw new IndexNotFoundException("This source is unavailable in the saved dossier revision.");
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
        Guid[] revisionIds = StatementIds(pages);
        if (revisionIds.Length == 0)
        {
            return [];
        }

        Dictionary<Guid, DossierStatementRevisionRow> statements = await StatementRows(revisionIds)
            .ToDictionaryAsync(static row => row.Statement.StatementRevisionId, ValidStatement, cancellationToken).ConfigureAwait(false);
        return DraftStatements(revisionIds, statements);
    }

    private static bool HasEmbeds(string json) =>
        json != StoredDocuments.EmptyList && StoredDocuments.ReadList<DossierEmbedDraft>(json).Length != 0;

    private DossierDraft DraftOf(DossierPageSnapshot main, (DossierPageSnapshot Page, string WhenToRead, Guid? ParentPageId)[] subpages,
        DossierSource[] sources, DossierStatementDraft[] statements) =>
        new(Entry.Id, Entry.RevisionId, Entry.RevisionId, Entry.Title, Entry.Description, Revision.ExecutiveSummary, DraftPage(main),
            subpages.Select(static link => new DossierLinkDraft(DraftPage(link.Page), link.WhenToRead, link.ParentPageId)).ToArray(),
            sources.Select(static source => source.Id).ToArray(), statements);

    private static DossierPageDraft DraftPage(DossierPageSnapshot page) => new(page.Id, page.Title, page.Markdown, page.Embeds);

    private IQueryable<DossierRecordingRevisionRow> Pages() =>
        _db.DossierRecordingRevisions.Where(page => page.DossierRowId == _dossierRowId);

    private IQueryable<DossierRecordingRevisionRow> MainPage() => Pages().Where(page => page.RecordingRevisionId == _mainPage);

    private static IQueryable<PageRow> PageRows(IQueryable<DossierRecordingRevisionRow> pages) =>
        pages.Select(static page => new PageRow(page, IndexDbContext.TimestampStorageClass(page.CreatedAtUtc)));

    private static async Task<DossierPageSnapshot> ReadPageAsync(IQueryable<DossierRecordingRevisionRow> pages, CancellationToken cancellationToken) =>
        ReadPage(await PageRows(pages).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false));

    private static DossierPageSnapshot ReadPage(PageRow? row)
    {
        if (row is null)
        {
            throw new IndexNotFoundException("This page is unavailable in the saved dossier revision.");
        }

        IndexDbContext.RequireTimestampStorage(row.StorageClass);
        return PageRowMapper.ToSnapshot(row.Page);
    }

    private IQueryable<SubpageRow> SubpageRows() => _db.DossierPageLinks
        .Where(link => link.RevisionRowId == _revisionRowId)
        .OrderBy(static link => link.Position)
        .Select(static link => new SubpageRow(link.Page, link.WhenToRead, link.ParentPageId,
            IndexDbContext.TimestampStorageClass(link.Page.CreatedAtUtc)));

    private static (DossierPageSnapshot Page, string WhenToRead, Guid? ParentPageId) ToSubpage(SubpageRow row)
    {
        IndexDbContext.RequireTimestampStorage(row.StorageClass);
        return (PageRowMapper.ToSnapshot(row.Page), row.WhenToRead, row.ParentPageId);
    }

    private IQueryable<DossierSource> SourceRecords() => AttachedSources()
        .OrderBy(static source => source.Document.OriginalFileName).ThenBy(static source => source.DocumentId)
        .Select(static source => new DossierSource(source.DocumentId, source.Document.OriginalFileName, source.Document.Size, source.Document.Digest));

    private static Guid[] StatementIds(IEnumerable<DossierPageSnapshot> pages) =>
        [.. pages.SelectMany(static page => page.Embeds).Select(static embed => embed.StatementRevisionId).Distinct()];

    private IQueryable<StatementRow> StatementRows(Guid[] revisionIds) => _db.DossierStatementRevisions
        .Where(statement => statement.DossierRowId == _dossierRowId && revisionIds.Contains(statement.StatementRevisionId))
        .Select(static statement => new StatementRow(statement, IndexDbContext.TimestampStorageClass(statement.CreatedAtUtc)));

    private static DossierStatementRevisionRow ValidStatement(StatementRow row)
    {
        IndexDbContext.RequireTimestampStorage(row.StorageClass);
        return row.Statement;
    }

    private static DossierStatementDraft[] DraftStatements(Guid[] revisionIds, Dictionary<Guid, DossierStatementRevisionRow> statements) =>
        [.. revisionIds.Select(id => statements.TryGetValue(id, out DossierStatementRevisionRow? statement)
            ? StatementRowMapper.ToDraft(statement)
            : throw new IndexStorageException("The saved dossier refers to a missing statement revision."))];

    private sealed record PageRow(DossierRecordingRevisionRow Page, string StorageClass);
    private sealed record SubpageRow(DossierRecordingRevisionRow Page, string WhenToRead, Guid? ParentPageId, string StorageClass);
    private sealed record StatementRow(DossierStatementRevisionRow Statement, string StorageClass);

    private IQueryable<DossierSourceRow> AttachedSources() => _db.DossierSources
        .Where(source => source.RevisionRowId == _revisionRowId && source.WorkspaceId == _workspace && source.IndexKey == _shortKey);

}
