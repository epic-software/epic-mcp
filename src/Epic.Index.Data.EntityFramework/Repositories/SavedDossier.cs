using Epic.Index;
using Epic.Index.Data.EntityFramework.RowMappers;
using Epic.Index.Data.EntityFramework.Rows;
using Epic.Index.Data.EntityFramework.StoredFormats;
using Epic.Index.Domain;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.EntityFramework.Repositories;

/// <summary>
/// Reads one saved dossier revision through the pages, statements and sources it pins.
/// </summary>
/// <remarks>
/// <see cref="DossierRepository"/> creates it. An instance belongs to one operation and reads inside its
/// transaction. Every query is scoped to the dossier and its index, so a stored pin cannot reach another
/// subject. Not safe for concurrent use.
/// </remarks>
internal sealed class SavedDossier : ISavedDossier
{
    private readonly IndexDataContext _db;
    private readonly Guid _workspace;
    private readonly string _shortKey;
    private readonly Guid _dossierRowId;
    private readonly Guid _revisionRowId;
    private readonly Guid _mainPage;

    /// <summary>
    /// Binds the reads to one retained revision.
    /// </summary>
    /// <param name="db">The operation-owned context.</param>
    /// <param name="workspace">The workspace that owns the index.</param>
    /// <param name="shortKey">The workspace-relative index key.</param>
    /// <param name="dossierId">The caller's dossier identity.</param>
    /// <param name="revision">The retained row of the revision.</param>
    internal SavedDossier(IndexDataContext db, Guid workspace, string shortKey, Guid dossierId, DossierRevisionRow revision)
    {
        _db = db;
        _workspace = workspace;
        _shortKey = shortKey;
        _dossierRowId = revision.DossierRowId;
        _revisionRowId = revision.RevisionRowId;
        _mainPage = revision.MainRecordingRevisionId;
        Revision = revision;
        Entry = DossierRowMapper.ToEntry(dossierId, revision);
    }

    /// <summary>
    /// Says whether this revision was read by the given unit of work, for the given workspace.
    /// </summary>
    /// <param name="db">The context of the unit that asks.</param>
    /// <param name="workspace">The workspace of the unit that asks.</param>
    /// <returns>True when rows of that unit may refer to the rows of this revision.</returns>
    internal bool IsOf(IndexDataContext db, Guid workspace) => ReferenceEquals(_db, db) && _workspace == workspace;

    /// <summary>
    /// The retained row of this revision, with the storage identities that later rows refer to.
    /// </summary>
    internal DossierRevisionRow Revision { get; }

    /// <inheritdoc/>
    public DossierEntry Entry { get; }

    /// <inheritdoc/>
    public string ExecutiveSummary => Revision.ExecutiveSummary;

    /// <inheritdoc/>
    public int Sequence => Revision.Sequence;

    /// <inheritdoc/>
    public string RequestHash => Revision.RequestHash;

    /// <inheritdoc/>
    public Task<DossierPageSnapshot> MainPageAsync(CancellationToken cancellationToken) =>
        ReadPageAsync(MainPage(), cancellationToken);

    /// <inheritdoc/>
    public Task<DossierPageSnapshot> PageAsync(Guid pageId, CancellationToken cancellationToken) =>
        ReadPageAsync(Pages().Where(page => page.RecordingId == pageId
            && (page.RecordingRevisionId == _mainPage || _db.DossierPageLinks.Any(link =>
                link.RevisionRowId == _revisionRowId && link.RecordingRevisionId == page.RecordingRevisionId))), cancellationToken);

    /// <inheritdoc/>
    /// <remarks>
    /// A page of only whitespace and no statement placements has no content. The database reduces Markdown to a flag.
    /// For a page without Markdown, the stored placements are read.
    /// </remarks>
    public async Task<DossierLink[]> LinksAsync(CancellationToken cancellationToken) => (await _db.DossierPageLinks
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

    /// <inheritdoc/>
    public Task<DossierSource[]> SourcesAsync(CancellationToken cancellationToken) =>
        SourceRecords().ToArrayAsync(cancellationToken);

    /// <inheritdoc/>
    public Task<bool> AttachesAsync(DocumentId documentId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(documentId);
        string id = documentId.Value;
        return AttachedSources().AnyAsync(source => source.DocumentId == id, cancellationToken);
    }

    /// <inheritdoc/>
    /// <remarks>One query reads the statements, whatever their number.</remarks>
    public async Task<DossierStatementDraft[]> StatementsAsync(IEnumerable<DossierPageSnapshot> pages, CancellationToken cancellationToken)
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

    /// <inheritdoc/>
    public async Task<(DossierDraft Draft, DossierSource[] Sources)> DraftAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DossierPageSnapshot main = await MainPageAsync(cancellationToken).ConfigureAwait(false);
        (DossierPageSnapshot Page, string WhenToRead, Guid? ParentPageId)[] subpages =
            [.. (await SubpageRows().ToListAsync(cancellationToken).ConfigureAwait(false)).Select(ToSubpage)];
        DossierSource[] sources = await SourcesAsync(cancellationToken).ConfigureAwait(false);
        DossierStatementDraft[] statements = await StatementsAsync([main, .. subpages.Select(static subpage => subpage.Page)],
            cancellationToken).ConfigureAwait(false);
        var draft = new DossierDraft(Entry.Id, Entry.RevisionId, Entry.RevisionId, Entry.Title, Entry.Description, Revision.ExecutiveSummary,
            DraftPage(main),
            subpages.Select(static link => new DossierLinkDraft(DraftPage(link.Page), link.WhenToRead, link.ParentPageId)).ToArray(),
            sources.Select(static source => source.Id).ToArray(), statements);
        return (draft, sources);
    }

    /// <inheritdoc/>
    /// <remarks>Three queries serve the whole window, whatever its size.</remarks>
    public async Task<DossierActivitySnapshot[]> HistoryAsync(int? beforeSequence, int limit, CancellationToken cancellationToken)
    {
        var last = beforeSequence is { } before ? Math.Min(Revision.Sequence, before - 1) : Revision.Sequence;
        if (last < 1)
        {
            return [];
        }

        var first = Math.Max(1, last - limit + 1);
        IQueryable<DossierRevisionRow> window = _db.DossierRevisions
            .Where(revision => revision.DossierRowId == _dossierRowId && revision.Sequence >= first && revision.Sequence <= last);

        var revisions = await window
            .OrderByDescending(revision => revision.Sequence)
            .Select(revision => new
            {
                revision.RevisionRowId,
                revision.RevisionId,
                revision.Sequence,
                revision.CreatedAtUtc,
                StorageClass = IndexDataContext.TimestampStorageClass(revision.CreatedAtUtc),
                revision.Title,
                revision.Description,
                revision.ExecutiveSummary,
                MainPage = new { revision.MainPage.RecordingId, revision.MainPage.RecordingRevisionId, revision.MainPage.Title }
            }).ToArrayAsync(cancellationToken).ConfigureAwait(false);
        foreach (var revision in revisions)
        {
            IndexDataContext.RequireTimestampStorage(revision.StorageClass, nullable: true);
        }

        // Reuse the window to read its page links without repeating its sequence bounds.
        ILookup<Guid, DossierLink> subpages = (await (
            from revision in window
            join link in _db.DossierPageLinks on revision.RevisionRowId equals link.RevisionRowId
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
        ILookup<Guid, DossierActivitySource> sources = (await _db.DossierSources
            .Where(source => revisionRowIds.Contains(source.RevisionRowId) && source.WorkspaceId == _workspace && IndexDataContext.SameText(source.IndexKey, _shortKey))
            .OrderBy(source => source.Document.OriginalFileName).ThenBy(source => source.DocumentId)
            .Select(source => new { source.RevisionRowId, source.DocumentId, source.Document.OriginalFileName })
            .ToListAsync(cancellationToken).ConfigureAwait(false))
            .ToLookup(row => row.RevisionRowId, row => new DossierActivitySource(row.DocumentId, row.OriginalFileName));

        return revisions.Select(revision => new DossierActivitySnapshot(revision.RevisionId, revision.Sequence,
            revision.CreatedAtUtc, revision.Title, revision.Description, revision.ExecutiveSummary,
            new DossierActivityPage(revision.MainPage.RecordingId, revision.MainPage.RecordingRevisionId, revision.MainPage.Title),
            subpages[revision.RevisionRowId].ToArray(), sources[revision.RevisionRowId].ToArray())).ToArray();
    }

    private static bool HasEmbeds(string json) =>
        json != StoredDocuments.EmptyList && StoredDocuments.ReadList<DossierEmbedDraft>(json).Length != 0;

    private static DossierPageDraft DraftPage(DossierPageSnapshot page) => new(page.Id, page.Title, page.Markdown, page.Embeds);

    private IQueryable<DossierRecordingRevisionRow> Pages() =>
        _db.DossierRecordingRevisions.Where(page => page.DossierRowId == _dossierRowId);

    private IQueryable<DossierRecordingRevisionRow> MainPage() => Pages().Where(page => page.RecordingRevisionId == _mainPage);

    private static async Task<DossierPageSnapshot> ReadPageAsync(IQueryable<DossierRecordingRevisionRow> pages, CancellationToken cancellationToken)
    {
        PageRow row = await pages.Select(static page => new PageRow(page, IndexDataContext.TimestampStorageClass(page.CreatedAtUtc)))
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false)
            ?? throw new IndexNotFoundException("This page is unavailable in the saved dossier revision.");
        IndexDataContext.RequireTimestampStorage(row.StorageClass);
        return PageRowMapper.ToSnapshot(row.Page);
    }

    private IQueryable<SubpageRow> SubpageRows() => _db.DossierPageLinks
        .Where(link => link.RevisionRowId == _revisionRowId)
        .OrderBy(static link => link.Position)
        .Select(static link => new SubpageRow(link.Page, link.WhenToRead, link.ParentPageId,
            IndexDataContext.TimestampStorageClass(link.Page.CreatedAtUtc)));

    private static (DossierPageSnapshot Page, string WhenToRead, Guid? ParentPageId) ToSubpage(SubpageRow row)
    {
        IndexDataContext.RequireTimestampStorage(row.StorageClass);
        return (PageRowMapper.ToSnapshot(row.Page), row.WhenToRead, row.ParentPageId);
    }

    private IQueryable<DossierSource> SourceRecords() => AttachedSources()
        .OrderBy(static source => source.Document.OriginalFileName).ThenBy(static source => source.DocumentId)
        .Select(static source => new DossierSource(source.DocumentId, source.Document.OriginalFileName, source.Document.Size, source.Document.Digest));

    private static Guid[] StatementIds(IEnumerable<DossierPageSnapshot> pages) =>
        [.. pages.SelectMany(static page => page.Embeds).Select(static embed => embed.StatementRevisionId).Distinct()];

    private IQueryable<StatementRow> StatementRows(Guid[] revisionIds) => _db.DossierStatementRevisions
        .Where(statement => statement.DossierRowId == _dossierRowId && revisionIds.Contains(statement.StatementRevisionId))
        .Select(static statement => new StatementRow(statement, IndexDataContext.TimestampStorageClass(statement.CreatedAtUtc)));

    private static DossierStatementRevisionRow ValidStatement(StatementRow row)
    {
        IndexDataContext.RequireTimestampStorage(row.StorageClass);
        return row.Statement;
    }

    private static DossierStatementDraft[] DraftStatements(Guid[] revisionIds, Dictionary<Guid, DossierStatementRevisionRow> statements) =>
        [.. revisionIds.Select(id => statements.TryGetValue(id, out DossierStatementRevisionRow? statement)
            ? StatementRowMapper.ToDraft(statement)
            : throw new IndexStorageException("The saved dossier refers to a missing statement revision."))];

    private IQueryable<DossierSourceRow> AttachedSources() => _db.DossierSources
        .Where(source => source.RevisionRowId == _revisionRowId && source.WorkspaceId == _workspace && IndexDataContext.SameText(source.IndexKey, _shortKey));

    private sealed record PageRow(DossierRecordingRevisionRow Page, string StorageClass);

    private sealed record SubpageRow(DossierRecordingRevisionRow Page, string WhenToRead, Guid? ParentPageId, string StorageClass);

    private sealed record StatementRow(DossierStatementRevisionRow Statement, string StorageClass);
}
