using Epic.Index;
using Microsoft.Data.Sqlite;

namespace Epic.Index.Data.Sql;

internal sealed partial class SqliteIndexStorageService
{
    /// <inheritdoc/>
    public DossierActivitySnapshot[] ReadDossierActivity(Guid workspaceId, string shortKey, Guid dossierId,
        int? beforeSequence, int limit) => ReadDossierSnapshot<DossierActivitySnapshot[]>(workspaceId, shortKey, dossierId, null, (db, transaction, head) =>
    {
        var last = beforeSequence is { } before ? Math.Min(head.Sequence, before - 1) : head.Sequence;
        if (last < 1)
        {
            return [];
        }

        var first = Math.Max(1, last - limit + 1);
        (string, object)[] range = [("$dossier", dossierId.ToString("D")), ("$first", first), ("$last", last)];
        List<DossierActivitySnapshot> revisions = Read(db, """
            SELECT v.RevisionId, v.Sequence, v.CreatedAtUtc, v.Title, v.Description, v.ExecutiveSummary,
                   r.RecordingId, r.RecordingRevisionId, r.Title
            FROM IndexDossierRevisions v JOIN IndexRecordingRevisions r
              ON r.DossierId = v.DossierId AND r.RecordingRevisionId = v.MainRecordingRevisionId
            WHERE v.DossierId = $dossier AND v.Sequence BETWEEN $first AND $last
            ORDER BY v.Sequence DESC
            """, row => new DossierActivitySnapshot(row.GetGuid(0), row.GetInt32(1),
                row.IsDBNull(2) ? null : row.GetFieldValue<DateTimeOffset>(2), row.GetString(3), row.GetString(4), row.GetString(5),
                new(row.GetGuid(6), row.GetGuid(7), row.GetString(8)), [], []), transaction, range);

        ILookup<Guid, DossierLink> pages = Read(db, """
            SELECT r.RecordingId, r.RecordingRevisionId, r.Title, l.WhenToRead, l.ParentPageId, l.RevisionId
            FROM IndexDossierRevisions v JOIN IndexDossierPageLinks l ON l.RevisionId = v.RevisionId
            JOIN IndexRecordingRevisions r ON r.DossierId = l.DossierId AND r.RecordingRevisionId = l.RecordingRevisionId
            WHERE v.DossierId = $dossier AND v.Sequence BETWEEN $first AND $last
            ORDER BY l.Position
            """, row => (RevisionId: row.GetGuid(5), Link: ReadLink(row)),
            transaction, range).ToLookup(row => row.RevisionId, row => row.Link);

        ILookup<Guid, DossierActivitySource> sources = Read(db, """
            SELECT s.RevisionId, d.DocumentId, d.OriginalFileName
            FROM IndexDossierRevisions v JOIN IndexDossierSources s ON s.RevisionId = v.RevisionId
            JOIN IndexDocuments d USING (WorkspaceId, IndexKey, DocumentId)
            WHERE v.DossierId = $dossier AND v.Sequence BETWEEN $first AND $last
              AND s.WorkspaceId = $workspace AND s.IndexKey = $key
            ORDER BY d.OriginalFileName, d.DocumentId
            """, row => (RevisionId: row.GetGuid(0), Source: new DossierActivitySource(row.GetString(1), row.GetString(2))),
            transaction, [.. range, ("$workspace", head.Workspace), ("$key", head.IndexKey)])
            .ToLookup(row => row.RevisionId, row => row.Source);

        return revisions.Select(revision => revision with
        {
            Subpages = pages[revision.RevisionId].ToArray(),
            Sources = sources[revision.RevisionId].ToArray()
        }).ToArray();
    });
}
