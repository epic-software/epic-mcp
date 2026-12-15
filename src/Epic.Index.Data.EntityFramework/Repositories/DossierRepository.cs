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
    public Task<Guid?> FindPageOwnerAsync(Guid pageId, CancellationToken cancellationToken) => (
        from pageRow in db.DossierRecordings
        where pageRow.WorkspaceId == workspace && pageRow.RecordingId == pageId
        join dossierRow in db.Dossiers on pageRow.DossierRowId equals dossierRow.DossierRowId
        select (Guid?)dossierRow.DossierId).SingleOrDefaultAsync(cancellationToken);

    /// <inheritdoc/>
    /// <remarks>
    /// The page revision pinned by the current dossier revision is preferred before any history is searched. The
    /// database compares the title and the Markdown, so neither lookup loads retained page bodies.
    /// </remarks>
    public async Task<Guid?> FindUnchangedPageAsync(ISavedDossier head, DossierPage page, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(page);
        DossierRevisionRow current = Own(head).Revision;
        Guid dossierRowId = current.DossierRowId;
        Guid pageId = page.Id;
        string title = page.Title;
        string markdown = page.Content;
        DossierEmbedDraft[] embeds = PageRowMapper.ToEmbeds(page);
        IQueryable<DossierRecordingRevisionRow> matchingText = db.DossierRecordingRevisions
            .Where(row => row.DossierRowId == dossierRowId && row.RecordingId == pageId
                && IndexDataContext.SameText(row.Title, title) && IndexDataContext.SameText(row.Markdown, markdown));

        var pinned = await matchingText
            .Where(row => row.RecordingRevisionId == current.MainRecordingRevisionId
                || db.DossierPageLinks.Any(link => link.RevisionRowId == current.RevisionRowId
                    && link.RecordingRevisionId == row.RecordingRevisionId))
            .Select(row => new { row.RecordingRevisionId, row.Embeds })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (pinned is not null && StoredDocuments.ReadList<DossierEmbedDraft>(pinned.Embeds).SequenceEqual(embeds))
        {
            return pinned.RecordingRevisionId;
        }

        // Compare placements by value before materializing timestamps. Unrelated history may contain unreadable times.
        Guid[] equivalentIds = [.. (await matchingText
                .Select(row => new { row.RecordingRevisionId, row.Embeds })
                .ToListAsync(cancellationToken).ConfigureAwait(false))
            .Where(row => MatchesHistoricalEmbeds(row.Embeds, embeds))
            .Select(row => row.RecordingRevisionId)];
        if (equivalentIds.Length == 0)
        {
            return null;
        }

        // Surface a damaged equivalent before ranking the valid candidates. SQLite otherwise sorts text
        // above integers and can let an unreadable timestamp decide which page we pin.
        var candidate = await matchingText
            .Where(row => equivalentIds.Contains(row.RecordingRevisionId))
            .OrderBy(row => IndexDataContext.TimestampStorageClass(row.CreatedAtUtc) == "integer"
                && row.CreatedAtUtc >= DateTimeOffset.MinValue && row.CreatedAtUtc <= DateTimeOffset.MaxValue)
            .ThenByDescending(row => row.CreatedAtUtc).ThenBy(row => row.RecordingRevisionId)
            .Select(row => new { row.RecordingRevisionId, row.CreatedAtUtc, StorageClass = IndexDataContext.TimestampStorageClass(row.CreatedAtUtc) })
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (candidate is null)
        {
            return null;
        }

        IndexDataContext.RequireTimestampStorage(candidate.StorageClass);
        return candidate.RecordingRevisionId;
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
