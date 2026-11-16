using Epic.Index;
using Epic.Index.Data.Sql.RowMappers;
using Epic.Index.Data.Sql.Rows;
using Epic.Index.Data.Sql.StoredFormats;
using Epic.Index.Domain;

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
internal sealed class PinStore(IndexDbContext db)
{
    /// <summary>
    /// Stages the statement revisions the dossier does not retain yet and verifies the ones it does.
    /// </summary>
    /// <param name="dossier">The dossier that owns the statements.</param>
    /// <param name="statements">The distinct statement revisions of the composition.</param>
    /// <param name="createdAt">The save time recorded on each new revision.</param>
    /// <exception cref="IndexConflictException">A retained statement revision is supplied with different content.</exception>
    /// <remarks>
    /// One query reads every retained revision, whatever the number of statements. Sources are compared by
    /// value, so the text a retained row was stored as does not matter.
    /// </remarks>
    internal void Retain(Guid dossier, IReadOnlyCollection<StatementRevision> statements, DateTimeOffset createdAt)
    {
        if (statements.Count == 0)
        {
            return;
        }

        Guid[] revisionIds = statements.Select(statement => statement.RevisionId).ToArray();
        var retained = db.DossierStatementRevisions
            .Where(row => row.DossierId == dossier && revisionIds.Contains(row.StatementRevisionId))
            .ToDictionary(row => row.StatementRevisionId);
        foreach (StatementRevision statement in statements)
        {
            SourceReferenceDraft[] sources = StatementRowMapper.ToSources(statement);
            if (!retained.TryGetValue(statement.RevisionId, out DossierStatementRevisionRow? original))
            {
                db.DossierStatementRevisions.Add(StatementRowMapper.ToRow(statement, dossier, sources, createdAt));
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
    /// <param name="dossier">The dossier that owns the page.</param>
    /// <param name="page">The admitted page with its unexpanded Markdown and statement placements.</param>
    /// <param name="createdAt">The save time recorded on a new revision.</param>
    /// <returns>The identity of the retained or newly staged page revision.</returns>
    /// <exception cref="ArgumentException">The page identity belongs to another dossier.</exception>
    /// <remarks>
    /// Unchanged content keeps its revision, so the activity view reports real edits only. A page costs two
    /// indexed lookups: its owner and, for a retained page, the search for unchanged content. That search
    /// stays per page, because the database compares the Markdown and no retained body is loaded. One owner
    /// query for all pages of a save removes statements but no measurable time, so that lookup is per page too.
    /// </remarks>
    internal Guid Pin(Guid dossier, DossierPage page, DateTimeOffset createdAt)
    {
        Guid pageId = page.Id;
        DossierEmbedDraft[] embeds = PageRowMapper.ToEmbeds(page);
        Guid? owner = db.DossierRecordings.Where(row => row.RecordingId == pageId).Select(row => (Guid?)row.DossierId).SingleOrDefault();
        if (owner is null)
        {
            db.DossierRecordings.Add(PageRowMapper.ToRow(pageId, dossier));
        }
        else if (owner != dossier)
        {
            throw new ArgumentException("Choose pages in this dossier.");
        }
        else if (UnchangedRevision(dossier, pageId, page.Title, page.Content, embeds) is { } unchanged)
        {
            return unchanged;
        }

        var revisionId = Guid.NewGuid();
        db.DossierRecordingRevisions.Add(PageRowMapper.ToRevisionRow(page, dossier, revisionId, embeds, createdAt));
        return revisionId;
    }

    private Guid? UnchangedRevision(Guid dossier, Guid pageId, string title, string markdown, DossierEmbedDraft[] embeds) =>
        db.DossierRecordingRevisions
            .Where(row => row.DossierId == dossier && row.RecordingId == pageId && row.Title == title && row.Markdown == markdown)
            .Select(row => new { row.RecordingRevisionId, row.CreatedAtUtc, row.Embeds })
            .AsEnumerable()
            // Placements are compared by value, so the text a retained row was stored as does not matter.
            .Where(row => StoredDocuments.ReadList<DossierEmbedDraft>(row.Embeds).SequenceEqual(embeds))
            // Ordered here by instant. Stored times do not all share one text form, so the database cannot order them,
            // and a page seldom has more than one revision with the same content.
            .OrderByDescending(row => row.CreatedAtUtc).ThenBy(row => row.RecordingRevisionId)
            .FirstOrDefault()?.RecordingRevisionId;
}
