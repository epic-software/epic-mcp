using System.Text.Json;
using Epic.Index;
using Epic.Index.Data.EntityFramework.RowMappers;
using Epic.Index.Data.EntityFramework.Rows;
using Epic.Index.Data.EntityFramework.StoredFormats;
using Epic.Index.Domain;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.EntityFramework.Repositories;

/// <summary>
/// Finds the saved revisions of the dossiers of one workspace and stages new ones with their pages, statements and sources.
/// </summary>
/// <remarks>
/// Bound to the context of one operation. Not safe for concurrent use. It decides nothing: a save is planned by its
/// use case, and this repository writes what the plan names. A retained revision is never rewritten.
/// </remarks>
/// <param name="db">The operation-owned context.</param>
/// <param name="workspace">The workspace every query is bound to.</param>
/// <param name="actor">The account that makes the revisions this repository adds, or null when the host knows none.</param>
internal sealed class DossierRepository(IndexDataContext db, Guid workspace, string? actor) : IDossierRepository
{
    // Bounds the parameters of one query, which name the pages, their titles and their texts.
    private const int PagesPerQuery = 500;

    /// <inheritdoc/>
    public async Task<IReadOnlyList<DossierEntry>> ListHeadsAsync(string shortKey, CancellationToken cancellationToken) =>
        await Heads(InIndex(shortKey)).ToArrayAsync(cancellationToken).ConfigureAwait(false);

    /// <inheritdoc/>
    /// <remarks>
    /// The dossiers of the page are chosen and limited first, and only their heads are joined, so the database reads
    /// no revision of a dossier outside the page.
    /// </remarks>
    public async Task<IReadOnlyList<DossierEntry>> ListHeadsAsync(string shortKey, Guid? after, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        IQueryable<DossierRow> dossiers = InIndex(shortKey);
        if (after is { } last)
        {
            dossiers = dossiers.Where(row => row.DossierId > last);
        }

        return await Heads(dossiers.OrderBy(row => row.DossierId).Take(count)).ToArrayAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<IReadOnlySet<DossierVersion>> RetainedAsync(string shortKey, IReadOnlyCollection<DossierVersion> versions,
        CancellationToken cancellationToken)
    {
        var requested = versions.ToHashSet();
        var found = new HashSet<DossierVersion>();
        // Bound provider parameter counts even for an index with many differing heads.
        foreach (Guid[] ids in requested.Select(version => version.RevisionId).Distinct().Chunk(500))
        {
            cancellationToken.ThrowIfCancellationRequested();
            DossierVersion[] candidates = await db.DossierRevisions
                .Where(row => row.WorkspaceId == workspace && IndexDataContext.SameText(row.Dossier.IndexKey, shortKey)
                    && ids.Contains(row.RevisionId))
                .Select(row => new DossierVersion(row.Dossier.DossierId, row.RevisionId))
                .ToArrayAsync(cancellationToken).ConfigureAwait(false);
            found.UnionWith(candidates.Where(requested.Contains));
        }

        return found;
    }

    /// <inheritdoc/>
    public async Task<ISavedDossier?> FindAsync(string shortKey, Guid dossierId, Guid? revisionId, CancellationToken cancellationToken)
    {
        IQueryable<DossierRevisionRow> revisions = db.DossierRevisions.Where(revision =>
            revision.WorkspaceId == workspace && IndexDataContext.SameText(revision.Dossier.IndexKey, shortKey) && revision.Dossier.DossierId == dossierId);
        if (revisionId is { } selected)
        {
            revisions = revisions.Where(revision => revision.RevisionId == selected);
        }

        // The newest first, so the first row is the current revision when none is selected.
        var saved = await revisions.OrderByDescending(revision => revision.Sequence)
            .Select(revision => new { Revision = revision, StorageClass = IndexDataContext.TimestampStorageClass(revision.CreatedAtUtc) })
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (saved is null)
        {
            return null;
        }

        IndexDataContext.RequireTimestampStorage(saved.StorageClass, nullable: true);
        return new SavedDossier(db, workspace, shortKey, dossierId, saved.Revision);
    }

    /// <inheritdoc/>
    public Task<bool> IsDossierUsedAsync(Guid dossierId, CancellationToken cancellationToken) =>
        db.Dossiers.AnyAsync(row => row.WorkspaceId == workspace && row.DossierId == dossierId, cancellationToken);

    /// <inheritdoc/>
    public Task<bool> IsRevisionUsedAsync(Guid revisionId, CancellationToken cancellationToken) =>
        db.DossierRevisions.AnyAsync(row => row.WorkspaceId == workspace && row.RevisionId == revisionId, cancellationToken);

    /// <inheritdoc/>
    public async Task<IReadOnlyDictionary<Guid, Guid>> FindPageOwnersAsync(IReadOnlyCollection<Guid> pageIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pageIds);
        var owners = new Dictionary<Guid, Guid>();
        foreach (Guid[] ids in pageIds.Chunk(PagesPerQuery))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var found = await (
                from pageRow in db.DossierRecordings
                where pageRow.WorkspaceId == workspace && ids.Contains(pageRow.RecordingId)
                join dossierRow in db.Dossiers on pageRow.DossierRowId equals dossierRow.DossierRowId
                select new { pageRow.RecordingId, dossierRow.DossierId }).ToArrayAsync(cancellationToken).ConfigureAwait(false);
            foreach (var page in found)
            {
                owners.Add(page.RecordingId, page.DossierId);
            }
        }

        return owners;
    }

    /// <inheritdoc/>
    /// <remarks>
    /// The database finds the rows whose title and Markdown are among those of the pages, so no other retained page body is
    /// loaded. It can match one page with the text of another, and may compare without case or spaces at the end, so a match
    /// counts only after an ordinal comparison here. The page revision pinned by the current dossier revision is preferred
    /// before any history.
    /// </remarks>
    public async Task<IReadOnlyDictionary<Guid, Guid>> FindUnchangedPagesAsync(ISavedDossier head, IReadOnlyCollection<DossierPage> pages,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pages);
        DossierRevisionRow current = Own(head).Revision;
        var unchanged = new Dictionary<Guid, Guid>();
        foreach (DossierPage[] some in pages.Chunk(PagesPerQuery))
        {
            cancellationToken.ThrowIfCancellationRequested();
            await FindUnchangedAsync(current, some.ToDictionary(static page => page.Id), unchanged, cancellationToken).ConfigureAwait(false);
        }

        return unchanged;
    }

    private async Task FindUnchangedAsync(DossierRevisionRow current, Dictionary<Guid, DossierPage> pages, Dictionary<Guid, Guid> unchanged,
        CancellationToken cancellationToken)
    {
        Guid dossierRowId = current.DossierRowId;
        Guid[] pageIds = [.. pages.Keys];
        string[] titles = [.. pages.Values.Select(static page => page.Title).Distinct(StringComparer.Ordinal)];
        string[] texts = [.. pages.Values.Select(static page => page.Content).Distinct(StringComparer.Ordinal)];
        var matches = (await db.DossierRecordingRevisions
                .Where(row => row.DossierRowId == dossierRowId && pageIds.Contains(row.RecordingId)
                    && titles.Contains(row.Title) && texts.Contains(row.Markdown))
                .Select(row => new
                {
                    row.RecordingId,
                    row.RecordingRevisionId,
                    row.Title,
                    row.Embeds,
                    IsPinned = row.RecordingRevisionId == current.MainRecordingRevisionId
                        || db.DossierPageLinks.Any(link => link.RevisionRowId == current.RevisionRowId
                            && link.RecordingRevisionId == row.RecordingRevisionId)
                })
                .ToArrayAsync(cancellationToken).ConfigureAwait(false))
            .Where(row => string.Equals(row.Title, pages[row.RecordingId].Title, StringComparison.Ordinal))
            .ToArray();

        HashSet<Guid> exact = await SameMarkdownAsync([.. matches.Where(static row => row.IsPinned).Select(static row => row.RecordingRevisionId)])
            .ConfigureAwait(false);
        foreach (var row in matches.Where(row => row.IsPinned && exact.Contains(row.RecordingRevisionId)))
        {
            if (StoredDocuments.ReadList<DossierEmbedDraft>(row.Embeds).SequenceEqual(PageRowMapper.ToEmbeds(pages[row.RecordingId])))
            {
                unchanged.Add(row.RecordingId, row.RecordingRevisionId);
            }
        }

        // Compare placements by value before materializing timestamps. Unrelated history may contain unreadable times.
        exact = await SameMarkdownAsync([.. matches
            .Where(row => !row.IsPinned && !unchanged.ContainsKey(row.RecordingId)
                && MatchesHistoricalEmbeds(row.Embeds, PageRowMapper.ToEmbeds(pages[row.RecordingId])))
            .Select(static row => row.RecordingRevisionId)]).ConfigureAwait(false);
        if (exact.Count == 0)
        {
            return;
        }

        // Surface a damaged equivalent before ranking the valid candidates. SQLite otherwise sorts text
        // above integers and can let an unreadable timestamp decide which page we pin.
        Guid[] equivalentIds = [.. exact];
        var ranked = await db.DossierRecordingRevisions
            .Where(row => row.DossierRowId == dossierRowId && equivalentIds.Contains(row.RecordingRevisionId))
            .OrderBy(row => IndexDataContext.TimestampStorageClass(row.CreatedAtUtc) == "integer"
                && row.CreatedAtUtc >= DateTimeOffset.MinValue && row.CreatedAtUtc <= DateTimeOffset.MaxValue)
            .ThenByDescending(row => row.CreatedAtUtc).ThenBy(row => row.RecordingRevisionId)
            .Select(row => new
            {
                row.RecordingId,
                row.RecordingRevisionId,
                row.CreatedAtUtc,
                StorageClass = IndexDataContext.TimestampStorageClass(row.CreatedAtUtc)
            })
            .ToArrayAsync(cancellationToken).ConfigureAwait(false);
        foreach (var row in ranked)
        {
            IndexDataContext.RequireTimestampStorage(row.StorageClass);
            unchanged.TryAdd(row.RecordingId, row.RecordingRevisionId);
        }

        // The revisions whose Markdown is that of their own page. One body at a time is in memory.
        async Task<HashSet<Guid>> SameMarkdownAsync(Guid[] revisionIds)
        {
            HashSet<Guid> same = [];
            if (revisionIds.Length == 0)
            {
                return same;
            }

            var bodies = db.DossierRecordingRevisions
                .Where(row => row.DossierRowId == dossierRowId && revisionIds.Contains(row.RecordingRevisionId))
                .Select(static row => new { row.RecordingId, row.RecordingRevisionId, row.Markdown })
                .AsAsyncEnumerable();
            await foreach (var row in bodies.WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                if (string.Equals(row.Markdown, pages[row.RecordingId].Content, StringComparison.Ordinal))
                {
                    same.Add(row.RecordingRevisionId);
                }
            }

            return same;
        }
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyDictionary<Guid, RetainedStatement>> FindStatementsAsync(ISavedDossier head,
        IReadOnlyCollection<Guid> revisionIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(revisionIds);
        Guid dossierRowId = Own(head).Revision.DossierRowId;
        Guid[] ids = [.. revisionIds];
        return (await db.DossierStatementRevisions
                .Where(row => row.DossierRowId == dossierRowId && ids.Contains(row.StatementRevisionId))
                .Select(row => new { Row = row, StorageClass = IndexDataContext.TimestampStorageClass(row.CreatedAtUtc) })
                .ToListAsync(cancellationToken).ConfigureAwait(false))
            .ToDictionary(row => row.Row.StatementRevisionId, row =>
            {
                IndexDataContext.RequireTimestampStorage(row.StorageClass);
                DossierStatementRevisionRow retained = row.Row;
                return new RetainedStatement(retained.StatementId, retained.Markdown,
                    () => StoredDocuments.ReadList<SourceReferenceDraft>(retained.Sources));
            });
    }

    /// <inheritdoc/>
    public void Add(string shortKey, DossierRevisionPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        DossierRevision revision = plan.Revision;
        DateTimeOffset createdAt = revision.CreatedAt;
        Guid dossierRowId;
        if (plan.Head is null)
        {
            DossierRow dossier = DossierRowMapper.ToRow(revision.Dossier.Id, workspace, shortKey);
            db.Dossiers.Add(dossier);
            dossierRowId = dossier.DossierRowId;
        }
        else
        {
            dossierRowId = Own(plan.Head).Revision.DossierRowId;
        }

        foreach (StatementRevision statement in plan.NewStatements)
        {
            db.DossierStatementRevisions.Add(StatementRowMapper.ToRow(statement, dossierRowId, StatementRowMapper.ToSources(statement), createdAt));
        }

        DossierRevisionRow row = DossierRowMapper.ToRevisionRow(revision, dossierRowId, workspace, Pin(plan.MainPage), plan.Sequence,
            plan.RequestHash, actor);
        db.DossierRevisions.Add(row);
        for (var position = 0; position < plan.Subpages.Count; position++)
        {
            db.DossierPageLinks.Add(DossierRowMapper.ToLinkRow(revision.Subpages[position], row.RevisionRowId, dossierRowId, position,
                Pin(plan.Subpages[position])));
        }

        db.DossierSources.AddRange(revision.SourceIds.Select(id => DossierRowMapper.ToSourceRow(row.RevisionRowId, workspace, shortKey, id.Value)));

        // The page revision that pins the content: the retained one, or a new one that is staged with its page when the page is new.
        Guid Pin(DossierPagePin pin)
        {
            if (pin.IsNewPage)
            {
                db.DossierRecordings.Add(PageRowMapper.ToRow(pin.Page.Id, dossierRowId, workspace));
            }

            if (pin.RetainedRevisionId is { } retained)
            {
                return retained;
            }

            var revisionId = Guid.NewGuid();
            db.DossierRecordingRevisions.Add(PageRowMapper.ToRevisionRow(pin.Page, dossierRowId, revisionId, PageRowMapper.ToEmbeds(pin.Page),
                createdAt));
            return revisionId;
        }
    }

    /// <inheritdoc/>
    public async Task AddSuccessorAsync(string shortKey, ISavedDossier head, DossierSuccessor successor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(successor);
        DossierRevisionRow previous = Own(head).Revision;
        DossierRevisionRow row = DossierRowMapper.ToSuccessor(previous, successor.RevisionId, successor.ExecutiveSummary,
            successor.RequestHash, successor.CreatedAt, actor);
        db.DossierRevisions.Add(row);
        db.DossierPageLinks.AddRange((await db.DossierPageLinks.Where(link => link.RevisionRowId == previous.RevisionRowId)
                .ToListAsync(cancellationToken).ConfigureAwait(false))
            .Select(link => DossierRowMapper.ToCopy(link, row.RevisionRowId)));
        db.DossierSources.AddRange((await db.DossierSources.Where(source => source.RevisionRowId == previous.RevisionRowId)
                .ToListAsync(cancellationToken).ConfigureAwait(false))
            .Select(source => DossierRowMapper.ToCopy(source, row.RevisionRowId)));
        db.DossierSources.Add(DossierRowMapper.ToSourceRow(row.RevisionRowId, workspace, shortKey, successor.DocumentId));
    }

    private IQueryable<DossierRow> InIndex(string shortKey) =>
        db.Dossiers.Where(row => row.WorkspaceId == workspace && IndexDataContext.SameText(row.IndexKey, shortKey));

    // The current revision of each of the given dossiers. When the dossiers are ordered and limited, EF Core orders the
    // joined heads the same way.
    private IQueryable<DossierEntry> Heads(IQueryable<DossierRow> dossiers)
    {
        IQueryable<DossierRevisionRow> revisions = db.DossierRevisions;

        // A join that starts at the dossier, on purpose. The newest sequence is then known per dossier, and the
        // database seeks the head on dossier and sequence. Written from the revision through its navigation, the
        // subquery depends on the revision itself and the database tests every revision of every dossier.
        return
            from dossier in dossiers
            join head in revisions on dossier.DossierRowId equals head.DossierRowId
            where head.Sequence == revisions.Where(revision => revision.DossierRowId == dossier.DossierRowId).Max(revision => revision.Sequence)
            select new DossierEntry(dossier.DossierId, head.RevisionId, head.Title, head.Description);
    }

    // A saved dossier of another storage, another unit or another workspace has no rows this unit may refer to, so it
    // cannot be a head here.
    private SavedDossier Own(ISavedDossier head) =>
        head is SavedDossier saved && saved.IsOf(db, workspace)
            ? saved
            : throw new ArgumentException("The saved dossier was not read in this unit of work.", nameof(head));

    /// <summary>
    /// Compares historical placements by value, treating unreadable stored placements as a non-match.
    /// </summary>
    private static bool MatchesHistoricalEmbeds(string storedEmbeds, DossierEmbedDraft[] embeds)
    {
        try
        {
            return StoredDocuments.ReadList<DossierEmbedDraft>(storedEmbeds).SequenceEqual(embeds);
        }
        catch (Exception error) when (error is JsonException or InvalidDataException)
        {
            // An unreadable historical revision cannot be reused.
            return false;
        }
    }
}
