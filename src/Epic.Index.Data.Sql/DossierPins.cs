using Epic.Index;
using Epic.Index.Data.Sql.Rows;
using Epic.Index.Data.Sql.StoredFormats;
using Epic.Index.Domain;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Stages the immutable page and statement revisions that one saved composition pins.
/// </summary>
/// <remarks>
/// An instance belongs to one write operation, which holds the writer lock. A retained revision is never
/// rewritten: unchanged page content keeps its revision, and a statement revision is accepted again only
/// with the same content.
/// </remarks>
/// <param name="db">The context of the write operation.</param>
/// <param name="dossier">The dossier that owns every pin.</param>
/// <param name="createdAt">The save time recorded on each new revision.</param>
internal sealed class DossierPins(IndexDbContext db, Guid dossier, DateTimeOffset createdAt)
{
    /// <summary>
    /// Stages the statement revisions the dossier does not retain yet and verifies the ones it does.
    /// </summary>
    /// <param name="statements">The distinct statement revisions of the composition.</param>
    /// <exception cref="IndexConflictException">A retained statement revision is supplied with different content.</exception>
    /// <remarks>
    /// One query reads every retained revision, whatever the number of statements. Sources are compared by
    /// value, so the text a retained row was stored as does not matter.
    /// </remarks>
    internal void Retain(IReadOnlyCollection<StatementRevision> statements)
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
            SourceReferenceDraft[] sources = statement.SourceReferences.Select(SourceReferenceDraft.FromDomain).ToArray();
            if (!retained.TryGetValue(statement.RevisionId, out DossierStatementRevisionRow? original))
            {
                db.Add(new DossierStatementRevisionRow
                {
                    DossierId = dossier,
                    StatementRevisionId = statement.RevisionId,
                    StatementId = statement.StatementId,
                    Markdown = statement.Content,
                    Sources = StoredDocuments.Write(sources),
                    CreatedAtUtc = createdAt
                });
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
    /// <param name="page">The admitted page with its unexpanded Markdown and statement placements.</param>
    /// <returns>The identity of the retained or newly staged page revision.</returns>
    /// <exception cref="ArgumentException">The page identity belongs to another dossier.</exception>
    /// <remarks>Unchanged content keeps its revision, so the activity view reports real edits only.</remarks>
    internal Guid Pin(DossierPage page)
    {
        Guid pageId = page.Id;
        DossierEmbedDraft[] embeds = page.StatementEmbeds
            .Select(embed => new DossierEmbedDraft(embed.RevisionId, embed.MarkdownOffset)).ToArray();
        Guid? owner = db.DossierRecordings.Where(row => row.RecordingId == pageId).Select(row => (Guid?)row.DossierId).SingleOrDefault();
        if (owner is null)
        {
            db.Add(new DossierRecordingRow { RecordingId = pageId, DossierId = dossier });
        }
        else if (owner != dossier)
        {
            throw new ArgumentException("Choose pages in this dossier.");
        }
        else if (UnchangedRevision(pageId, page.Title, page.Content, embeds) is { } unchanged)
        {
            return unchanged;
        }

        var revisionId = Guid.NewGuid();
        db.Add(new DossierRecordingRevisionRow
        {
            DossierId = dossier,
            RecordingRevisionId = revisionId,
            RecordingId = pageId,
            Title = page.Title,
            Markdown = page.Content,
            Embeds = StoredDocuments.Write(embeds),
            CreatedAtUtc = createdAt
        });
        return revisionId;
    }

    private Guid? UnchangedRevision(Guid pageId, string title, string markdown, DossierEmbedDraft[] embeds) =>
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
