using System.Text.Json;
using Epic.Index;
using Epic.Index.Data.Sql.RowMappers;
using Epic.Index.Data.Sql.Rows;
using Epic.Index.Data.Sql.StoredFormats;
using Epic.Index.Domain;
using Epic.Primitives;

namespace Epic.Index.Data.Sql.Stores;

/// <summary>
/// Stages the immutable page and statement revisions that a saved composition pins.
/// </summary>
/// <remarks>
/// Call it under the writer lock. A retained revision is never rewritten: unchanged page content keeps its
/// revision, and a statement revision is accepted again only with the same content. Bound to the context
/// of one operation. Not safe for concurrent use.
/// </remarks>
/// <param name="db">The operation-owned context.</param>
/// <param name="head">The dossier revision whose unchanged page pins take precedence.</param>
/// <param name="workspace">The workspace whose dossiers can claim a page identity.</param>
internal sealed class PinStore(IndexDbContext db, DossierRevisionRow? head, Guid workspace)
{
    /// <summary>
    /// Stages the statement revisions the dossier does not retain yet and verifies the ones it does.
    /// </summary>
    /// <param name="dossierRowId">The dossier that owns the statements.</param>
    /// <param name="statements">The distinct statement revisions of the composition.</param>
    /// <param name="createdAt">The save time recorded on each new revision.</param>
    /// <exception cref="IndexConflictException">A retained statement revision is supplied with different content.</exception>
    /// <remarks>
    /// One query reads every retained revision, whatever the number of statements. Sources are compared by
    /// value, so the text a retained row was stored as does not matter.
    /// </remarks>
    internal void Retain(Guid dossierRowId, IReadOnlyCollection<StatementRevision> statements, DateTimeOffset createdAt)
    {
        if (statements.Count == 0)
        {
            return;
        }

        Guid[] revisionIds = statements.Select(statement => statement.RevisionId).ToArray();
        var retained = db.DossierStatementRevisions
            .Where(row => row.DossierRowId == dossierRowId && revisionIds.Contains(row.StatementRevisionId))
            .Select(row => new { Row = row, StorageClass = IndexDbContext.TimestampStorageClass(row.CreatedAtUtc) })
            .AsEnumerable()
            .ToDictionary(row => row.Row.StatementRevisionId, row =>
            {
                IndexDbContext.RequireTimestampStorage(row.StorageClass);
                return row.Row;
            });
        foreach (StatementRevision statement in statements)
        {
            SourceReferenceDraft[] sources = StatementRowMapper.ToSources(statement);
            if (!retained.TryGetValue(statement.RevisionId, out DossierStatementRevisionRow? original))
            {
                db.DossierStatementRevisions.Add(StatementRowMapper.ToRow(statement, dossierRowId, sources, createdAt));
            }
            else if (original.StatementId != statement.StatementId || original.Markdown != statement.Content
                || !StoredDocuments.ReadList<SourceReferenceDraft>(original.Sources).SequenceEqual(sources))
            {
                throw new IndexConflictException("A pinned statement revision cannot be changed. Supply a new revision ID.");
            }
        }
    }

    /// <summary>
    /// Returns the page revision that pins this content, staging the page or a new revision when needed.
    /// </summary>
    /// <param name="dossierRowId">The dossier that owns the page.</param>
    /// <param name="page">The admitted page with its unexpanded Markdown and statement placements.</param>
    /// <param name="createdAt">The save time recorded on a new revision.</param>
    /// <returns>The identity of the retained or newly staged page revision.</returns>
    /// <exception cref="InputRuleException">The page identity belongs to another dossier in this workspace.</exception>
    /// <remarks>
    /// An unchanged page keeps the revision pinned by the current dossier before any history is searched.
    /// The database compares Markdown, so neither lookup loads retained page bodies.
    /// </remarks>
    internal Guid Pin(Guid dossierRowId, DossierPage page, DateTimeOffset createdAt)
    {
        Guid pageId = page.Id;
        DossierEmbedDraft[] embeds = PageRowMapper.ToEmbeds(page);
        Guid? owner = (
            from pageRow in db.DossierRecordings
            join dossierRow in db.Dossiers on pageRow.DossierRowId equals dossierRow.DossierRowId
            where pageRow.RecordingId == pageId && dossierRow.WorkspaceId == workspace
            select (Guid?)pageRow.DossierRowId).SingleOrDefault();
        if (owner is null)
        {
            db.DossierRecordings.Add(PageRowMapper.ToRow(pageId, dossierRowId));
        }
        else if (owner != dossierRowId)
        {
            throw new InputRuleException("Choose pages in this dossier.");
        }
        else if (UnchangedRevision(dossierRowId, pageId, page.Title, page.Content, embeds) is { } unchanged)
        {
            return unchanged;
        }

        var revisionId = Guid.NewGuid();
        db.DossierRecordingRevisions.Add(PageRowMapper.ToRevisionRow(page, dossierRowId, revisionId, embeds, createdAt));
        return revisionId;
    }

    /// <summary>
    /// Prefers the current pin, then looks for the newest historical revision with equivalent content.
    /// </summary>
    private Guid? UnchangedRevision(Guid dossierRowId, Guid pageId, string title, string markdown, DossierEmbedDraft[] embeds)
    {
        IQueryable<DossierRecordingRevisionRow> matchingText = db.DossierRecordingRevisions
            .Where(row => row.DossierRowId == dossierRowId && row.RecordingId == pageId && row.Title == title && row.Markdown == markdown);
        if (head is not null)
        {
            var current = matchingText
                .Where(row => row.RecordingRevisionId == head.MainRecordingRevisionId
                    || db.DossierPageLinks.Any(link => link.RevisionRowId == head.RevisionRowId
                        && link.RecordingRevisionId == row.RecordingRevisionId))
                .Select(row => new { row.RecordingRevisionId, row.Embeds })
                .SingleOrDefault();

            if (current is not null && StoredDocuments.ReadList<DossierEmbedDraft>(current.Embeds).SequenceEqual(embeds))
            {
                return current.RecordingRevisionId;
            }
        }

        // Compare placements by value before materializing timestamps. Unrelated history may contain unreadable times.
        Guid[] equivalentIds = matchingText
            .Select(row => new { row.RecordingRevisionId, row.Embeds })
            .AsEnumerable()
            .Where(row => MatchesHistoricalEmbeds(row.Embeds, embeds))
            .Select(row => row.RecordingRevisionId)
            .ToArray();
        if (equivalentIds.Length == 0)
        {
            return null;
        }

        // Surface a damaged equivalent before ranking the valid candidates. SQLite otherwise sorts text
        // above integers and can let an unreadable timestamp decide which page we pin.
        var candidate = matchingText
            .Where(row => equivalentIds.Contains(row.RecordingRevisionId))
            .OrderBy(row => IndexDbContext.TimestampStorageClass(row.CreatedAtUtc) == "integer"
                && row.CreatedAtUtc >= DateTimeOffset.MinValue && row.CreatedAtUtc <= DateTimeOffset.MaxValue)
            .ThenByDescending(row => row.CreatedAtUtc).ThenBy(row => row.RecordingRevisionId)
            .Select(row => new { row.RecordingRevisionId, row.CreatedAtUtc, StorageClass = IndexDbContext.TimestampStorageClass(row.CreatedAtUtc) })
            .FirstOrDefault();
        if (candidate is null)
        {
            return null;
        }

        IndexDbContext.RequireTimestampStorage(candidate.StorageClass);
        return candidate.RecordingRevisionId;
    }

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
