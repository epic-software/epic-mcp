using Microsoft.EntityFrameworkCore;
using Epic.Index;
using System.Text;
using System.Text.Json;
using Epic.Index.Domain;
using Epic.Mcp;
using Microsoft.Data.Sqlite;

namespace Epic.Index.Data.Sql;

internal sealed partial class SqliteIndexStorageService
{
    /// <inheritdoc/>
    public IReadOnlyList<DossierEntry> ListDossiers(Guid workspaceId, string shortKey) => Execute(db =>
        Read(db, """
            SELECT d.DossierId, v.RevisionId, v.Title, v.Description
            FROM IndexDossiers d JOIN IndexDossierRevisions v ON v.DossierId = d.DossierId
            WHERE d.WorkspaceId = $workspace AND d.IndexKey = $key
              AND v.Sequence = (SELECT MAX(head.Sequence) FROM IndexDossierRevisions head WHERE head.DossierId = d.DossierId)
            ORDER BY v.Title, d.DossierId
            """, ReadDossierEntry, null, ("$workspace", GetWorkspaceId(db, workspaceId)), ("$key", shortKey)));

    /// <inheritdoc/>
    /// <remarks>
    /// Requires an application-normalized draft and its hash. Checks retained upload passages with an
    /// ordinal substring match, enforces immutable statement revisions and compares the expected head
    /// in one transaction. Identical replay returns before any revision time is rewritten.
    /// </remarks>
    public DossierEntry SaveDossier(Guid workspaceId, string shortKey, DossierDraft draft, string requestHash,
        DateTimeOffset createdAtUtc, CancellationToken cancellationToken) => Execute(db =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var transaction = db.BeginTransaction(deferred: false);
        var workspace = GetWorkspaceId(db, workspaceId, transaction);
        var dossier = draft.DossierId.ToString("D");
        var revision = draft.RevisionId.ToString("D");
        var created = createdAtUtc.ToString("O");

        var replay = FindDossier(db, transaction, workspace, shortKey, draft.DossierId, draft.RevisionId);
        if (replay is not null)
        {
            if (replay.RequestHash != requestHash)
                throw new InvalidOperationException("This dossier revision ID was already used for a different draft.");
            return replay.Entry;
        }
        if (Read(db, "SELECT 1 FROM IndexDossierRevisions WHERE RevisionId = $revision", row => row.GetInt32(0), transaction,
                ("$revision", revision)).Count != 0)
            throw new InvalidOperationException("This dossier revision ID was already used for a different draft.");
        var head = FindDossier(db, transaction, workspace, shortKey, draft.DossierId, null);
        if (head?.Entry.RevisionId != draft.ExpectedRevisionId)
            throw new InvalidOperationException("The dossier changed. Reload its current revision before saving.");

        if (head is null && Write(db, transaction, """
                INSERT INTO IndexDossiers (DossierId, WorkspaceId, IndexKey)
                SELECT $dossier, WorkspaceId, IndexKey FROM Indexes WHERE WorkspaceId = $workspace AND IndexKey = $key
                ON CONFLICT (DossierId) DO NOTHING
                """, ("$dossier", dossier), ("$workspace", workspace), ("$key", shortKey)) != 1)
            throw new ArgumentException("Choose an index and an unused dossier identity.");

        var statements = draft.Statements!;
        VerifySourcePassages(db, transaction, workspace, shortKey, statements, cancellationToken);
        foreach (var statement in statements)
        {
            cancellationToken.ThrowIfCancellationRequested();
            WriteStatement(db, transaction, dossier, statement, created);
        }
        var main = WriteRecording(db, transaction, dossier, draft.MainPage, created);
        Write(db, transaction, """
            INSERT INTO IndexDossierRevisions
                (RevisionId, DossierId, MainRecordingRevisionId, Sequence, Title, Description, ExecutiveSummary, RequestHash, CreatedAtUtc)
            VALUES ($revision, $dossier, $main, $sequence, $title, $description, $summary, $hash, $created)
            """, ("$revision", revision), ("$dossier", dossier), ("$main", main), ("$sequence", (head?.Sequence ?? 0) + 1),
            ("$title", draft.Title), ("$description", draft.Description!), ("$summary", draft.ExecutiveSummary), ("$hash", requestHash), ("$created", created));

        var targets = draft.Subpages.Select(link =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            return WriteRecording(db, transaction, dossier, link.Page, created);
        }).ToArray();
        for (var position = 0; position < targets.Length; position++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var link = draft.Subpages[position];
            Write(db, transaction, """
                INSERT INTO IndexDossierPageLinks (RevisionId, Position, DossierId, RecordingRevisionId, WhenToRead, ParentPageId)
                VALUES ($revision, $position, $dossier, $target, $guidance, $parent)
                """, ("$revision", revision), ("$position", position), ("$dossier", dossier), ("$target", targets[position]),
                ("$guidance", link.WhenToRead), ("$parent", SqlId(link.ParentPageId)));
        }
        foreach (var sourceId in draft.SourceIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Write(db, transaction, """
                    INSERT INTO IndexDossierSources (RevisionId, WorkspaceId, IndexKey, DocumentId)
                    SELECT $revision, WorkspaceId, IndexKey, DocumentId FROM IndexDocuments
                    WHERE WorkspaceId = $workspace AND IndexKey = $key AND DocumentId = $document
                    """, ("$revision", revision), ("$workspace", workspace), ("$key", shortKey), ("$document", sourceId)) != 1)
                throw new ArgumentException("Choose source documents from this index.");
        }
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
        return new DossierEntry(draft.DossierId, draft.RevisionId, draft.Title, draft.Description!);
    });

    /// <inheritdoc/>
    public DossierOutline ReadDossier(Guid workspaceId, string shortKey, Guid dossierId, Guid? revisionId) =>
        ReadDossierSnapshot(workspaceId, shortKey, dossierId, revisionId, (db, transaction, saved) =>
        {
            var main = ReadPinnedPage(db, transaction, saved, null);
            return new DossierOutline(saved.Entry, saved.ExecutiveSummary, main, ReadLinks(db, transaction, saved), ReadSources(db, transaction, saved),
                ReadStatements(db, transaction, dossierId, [main]));
        });

    /// <inheritdoc/>
    public (DossierPageSnapshot Page, DossierStatementDraft[] Statements) ReadDossierPage(Guid workspaceId, string shortKey,
        Guid dossierId, Guid revisionId, Guid pageId) => ReadDossierSnapshot(workspaceId, shortKey, dossierId, revisionId,
        (db, transaction, saved) =>
        {
            var page = ReadPinnedPage(db, transaction, saved, pageId);
            return (page, ReadStatements(db, transaction, dossierId, [page]));
        });

    /// <inheritdoc/>
    public byte[] ReadDossierSource(Guid workspaceId, string shortKey, Guid dossierId, Guid revisionId, DocumentId documentId) =>
        ReadDossierSnapshot(workspaceId, shortKey, dossierId, revisionId, (db, transaction, saved) =>
        {
            var sources = Read(db, """
                SELECT 1 FROM IndexDossierSources
                WHERE RevisionId = $revision AND WorkspaceId = $workspace AND IndexKey = $key AND DocumentId = $document
                """, row => row.GetInt32(0), transaction, ("$revision", saved.Entry.RevisionId.ToString("D")),
                ("$workspace", saved.Workspace), ("$key", saved.IndexKey), ("$document", documentId.Value));
            if (sources.Count != 1) throw new ArgumentException("This source is unavailable in the saved dossier revision.");
            return ReadDocument(db, saved.Workspace, saved.IndexKey, documentId.Value, transaction);
        });

    /// <inheritdoc/>
    public DossierDraft EditDossier(Guid workspaceId, string shortKey, Guid dossierId) =>
        ReadDossierSnapshot(workspaceId, shortKey, dossierId, null, (db, transaction, saved) =>
        {
            var main = ReadPinnedPage(db, transaction, saved, null);
            var links = ReadLinks(db, transaction, saved);
            var pinnedPages = ReadPinnedPages(db, transaction, saved).ToDictionary(page => page.Id);
            var pages = links.Select(link => pinnedPages[link.PageId]).ToArray();
            var statements = ReadStatements(db, transaction, dossierId, [main, .. pages]);
            return new DossierDraft(dossierId, saved.Entry.RevisionId, saved.Entry.RevisionId, saved.Entry.Title, saved.Entry.Description,
                saved.ExecutiveSummary, DraftPage(main),
                links.Zip(pages, (link, page) => new DossierLinkDraft(DraftPage(page), link.WhenToRead, link.ParentPageId)).ToArray(),
                ReadSources(db, transaction, saved).Select(source => source.Id).ToArray(), statements);
        });

    private T ReadDossierSnapshot<T>(Guid workspaceId, string shortKey, Guid dossierId, Guid? revisionId,
        Func<SqliteConnection, SqliteTransaction, SavedDossier, T> read) => Execute(db =>
    {
        using var transaction = db.BeginTransaction(deferred: true);
        var workspace = GetWorkspaceId(db, workspaceId, transaction);
        var saved = FindDossier(db, transaction, workspace, shortKey, dossierId, revisionId)
            ?? throw new ArgumentException("This dossier revision is unavailable in the selected index.");
        var result = read(db, transaction, saved);
        transaction.Commit();
        return result;
    });

    private static SavedDossier? FindDossier(SqliteConnection db, SqliteTransaction transaction, string workspace,
        string shortKey, Guid dossierId, Guid? revisionId)
    {
        using var context = IndexDbContext.Borrow(db, transaction);
        var dossier = dossierId.ToString("D");
        var query = from item in context.Set<DossierRow>().AsNoTracking()
                    join revision in context.Set<DossierRevisionRow>().AsNoTracking() on item.DossierId equals revision.DossierId
                    where item.WorkspaceId == workspace && item.IndexKey == shortKey && item.DossierId == dossier
                    select revision;
        if (revisionId is { } selected) { var id = selected.ToString("D"); query = query.Where(revision => revision.RevisionId == id); }
        var saved = query.OrderByDescending(revision => revision.Sequence).FirstOrDefault();
        return saved is null ? null : new(new(dossierId, Guid.Parse(saved.RevisionId), saved.Title, saved.Description),
            workspace, shortKey, saved.MainRecordingRevisionId, saved.Sequence, saved.RequestHash, saved.ExecutiveSummary);
    }

    private static DossierPageSnapshot[] ReadPinnedPages(SqliteConnection db, SqliteTransaction transaction, SavedDossier saved)
    {
        using var context = IndexDbContext.Borrow(db, transaction);
        var revision = saved.Entry.RevisionId.ToString("D");
        var pages = (from link in context.Set<DossierPageLinkRow>().AsNoTracking()
                     join page in context.Set<DossierRecordingRevisionRow>().AsNoTracking()
                         on new { link.DossierId, link.RecordingRevisionId } equals new { page.DossierId, page.RecordingRevisionId }
                     where link.RevisionId == revision
                     orderby link.Position
                     select page).ToArray();
        return pages.Select(PageSnapshot).ToArray();
    }

    private static DossierPageSnapshot PageSnapshot(DossierRecordingRevisionRow page) => new(Guid.Parse(page.RecordingId), Guid.Parse(page.RecordingRevisionId),
        page.Title, page.Markdown, JsonSerializer.Deserialize<DossierEmbedDraft[]>(page.Embeds, ModuleContract.Json)!);

    private static DossierPageSnapshot ReadPinnedPage(SqliteConnection db, SqliteTransaction transaction, SavedDossier saved,
        Guid? pageId) => Read(db, """
        SELECT r.RecordingId, r.RecordingRevisionId, r.Title, r.Markdown, r.Embeds FROM IndexRecordingRevisions r
        WHERE r.DossierId = $dossier AND
        """ + (pageId is null ? " r.RecordingRevisionId = $main" : """
          r.RecordingId = $page AND (r.RecordingRevisionId = $main OR EXISTS (
               SELECT 1 FROM IndexDossierPageLinks link
               WHERE link.RevisionId = $revision AND link.RecordingRevisionId = r.RecordingRevisionId))
        """), row => new DossierPageSnapshot(row.GetGuid(0), row.GetGuid(1), row.GetString(2), row.GetString(3),
            JsonSerializer.Deserialize<DossierEmbedDraft[]>(row.GetString(4), ModuleContract.Json)!), transaction,
        ("$dossier", saved.Entry.Id.ToString("D")), ("$page", SqlId(pageId)), ("$main", saved.MainRecordingRevisionId),
        ("$revision", saved.Entry.RevisionId.ToString("D"))).SingleOrDefault()
        ?? throw new ArgumentException("This page is unavailable in the saved dossier revision.");

    private static DossierLink[] ReadLinks(SqliteConnection db, SqliteTransaction transaction, SavedDossier saved) => Read(db, """
        SELECT r.RecordingId, r.RecordingRevisionId, r.Title, l.WhenToRead, l.ParentPageId,
               trim(r.Markdown, char(9, 10, 13, 32)) <> '' OR r.Embeds <> '[]'
        FROM IndexDossierPageLinks l JOIN IndexRecordingRevisions r
          ON r.DossierId = l.DossierId AND r.RecordingRevisionId = l.RecordingRevisionId
        WHERE l.RevisionId = $revision ORDER BY l.Position
        """, row => ReadLink(row) with { HasContent = row.GetBoolean(5) }, transaction,
        ("$revision", saved.Entry.RevisionId.ToString("D"))).ToArray();

    private static DossierLink ReadLink(SqliteDataReader row) =>
        new(row.GetGuid(0), row.GetGuid(1), row.GetString(2), row.GetString(3), row.IsDBNull(4) ? null : row.GetGuid(4));

    private static DossierSource[] ReadSources(SqliteConnection db, SqliteTransaction transaction, SavedDossier saved) => Read(db, """
        SELECT d.DocumentId, d.OriginalFileName, d.Size, d.Digest
        FROM IndexDossierSources s JOIN IndexDocuments d USING (WorkspaceId, IndexKey, DocumentId)
        WHERE s.RevisionId = $revision AND s.WorkspaceId = $workspace AND s.IndexKey = $key
        ORDER BY d.OriginalFileName, d.DocumentId
        """, row => new DossierSource(row.GetString(0), row.GetString(1), row.GetInt64(2), row.GetString(3)), transaction,
        ("$revision", saved.Entry.RevisionId.ToString("D")), ("$workspace", saved.Workspace), ("$key", saved.IndexKey)).ToArray();

    private static DossierStatementDraft[] ReadStatements(SqliteConnection db, SqliteTransaction transaction, Guid dossierId,
        DossierPageSnapshot[] pages)
    {
        var revisionIds = pages.SelectMany(page => page.Embeds).Select(embed => embed.StatementRevisionId.ToString("D")).Distinct(StringComparer.Ordinal).ToArray();
        if (revisionIds.Length == 0) return [];
        using var context = IndexDbContext.Borrow(db, transaction);
        var dossier = dossierId.ToString("D");
        var statements = context.Set<DossierStatementRevisionRow>().AsNoTracking()
            .Where(statement => statement.DossierId == dossier && revisionIds.Contains(statement.StatementRevisionId))
            .ToDictionary(statement => statement.StatementRevisionId, StringComparer.Ordinal);
        return revisionIds.Select(id => statements.TryGetValue(id, out var statement)
            ? new DossierStatementDraft(Guid.Parse(statement.StatementId), Guid.Parse(statement.StatementRevisionId), statement.Markdown,
                JsonSerializer.Deserialize<SourceReference[]>(statement.Sources, ModuleContract.Json)!)
            : throw new IndexStorageException("The saved dossier refers to a missing statement revision.")).ToArray();
    }

    private static void VerifySourcePassages(SqliteConnection db, SqliteTransaction transaction, string workspace, string shortKey,
        DossierStatementDraft[] statements, CancellationToken cancellationToken)
    {
        var citations = statements.SelectMany(statement => statement.Sources).Where(source => source.DocumentId is not null);
        foreach (var document in citations.GroupBy(source => source.DocumentId!))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var markdown = Encoding.UTF8.GetString(ReadDocument(db, workspace, shortKey, document.Key, transaction));
            if (document.Any(citation => !markdown.Contains(citation.ExactPassage, StringComparison.Ordinal)))
                throw new ArgumentException("A cited passage does not match its uploaded source.");
        }
    }

    private static void WriteStatement(SqliteConnection db, SqliteTransaction transaction, string dossier,
        DossierStatementDraft statement, string createdAt)
    {
        var revision = statement.RevisionId.ToString("D");
        var identity = statement.Id.ToString("D");
        var sources = JsonSerializer.Serialize(statement.Sources, ModuleContract.Json);
        if (Write(db, transaction, """
                INSERT INTO IndexStatementRevisions (DossierId, StatementRevisionId, StatementId, Markdown, Sources, CreatedAtUtc)
                VALUES ($dossier, $revision, $statement, $markdown, $sources, $created)
                ON CONFLICT (DossierId, StatementRevisionId) DO NOTHING
                """, ("$dossier", dossier), ("$revision", revision), ("$statement", identity), ("$markdown", statement.Markdown),
                ("$sources", sources), ("$created", createdAt)) != 0) return;

        var original = Read(db, """
            SELECT StatementId, Markdown, Sources FROM IndexStatementRevisions
            WHERE DossierId = $dossier AND StatementRevisionId = $revision
            """, row => (row.GetString(0), row.GetString(1), row.GetString(2)), transaction, ("$dossier", dossier),
            ("$revision", revision)).Single();
        if (original != (identity, statement.Markdown, sources))
            throw new InvalidOperationException("A pinned statement revision cannot be changed. Supply a new revision ID.");
    }

    private static string WriteRecording(SqliteConnection db, SqliteTransaction transaction, string dossier,
        DossierPageDraft page, string createdAt)
    {
        var identity = page.Id.ToString("D");
        Write(db, transaction, """
            INSERT INTO IndexRecordings (RecordingId, DossierId) VALUES ($page, $dossier)
            ON CONFLICT (RecordingId) DO NOTHING
            """, ("$page", identity), ("$dossier", dossier));
        var owner = Read(db, "SELECT DossierId FROM IndexRecordings WHERE RecordingId = $page",
            row => row.GetString(0), transaction, ("$page", identity)).Single();
        if (owner != dossier) throw new ArgumentException("Choose pages in this dossier.");

        var embeds = JsonSerializer.Serialize(page.Embeds, ModuleContract.Json);
        var existing = Read(db, """
            SELECT RecordingRevisionId FROM IndexRecordingRevisions
            WHERE DossierId = $dossier AND RecordingId = $page AND Title = $title AND Markdown = $markdown AND Embeds = $embeds
            ORDER BY CreatedAtUtc DESC, RecordingRevisionId LIMIT 1
            """, row => row.GetString(0), transaction, ("$dossier", dossier), ("$page", identity), ("$title", page.Title),
            ("$markdown", page.Markdown), ("$embeds", embeds)).SingleOrDefault();
        if (existing is not null) return existing;

        var revision = Guid.NewGuid().ToString("D");
        Write(db, transaction, """
            INSERT INTO IndexRecordingRevisions (DossierId, RecordingRevisionId, RecordingId, Title, Markdown, Embeds, CreatedAtUtc)
            VALUES ($dossier, $revision, $page, $title, $markdown, $embeds, $created)
            """, ("$dossier", dossier), ("$revision", revision), ("$page", identity), ("$title", page.Title),
            ("$markdown", page.Markdown), ("$embeds", embeds), ("$created", createdAt));
        return revision;
    }

    private static int Write(SqliteConnection db, SqliteTransaction transaction, string sql, params (string Name, object Value)[] parameters)
    {
        using var command = Command(db, sql, parameters);
        command.Transaction = transaction;
        return command.ExecuteNonQuery();
    }

    private static object SqlId(Guid? id) => (object?)id?.ToString("D") ?? DBNull.Value;

    private static DossierEntry ReadDossierEntry(SqliteDataReader row) =>
        new(row.GetGuid(0), row.GetGuid(1), row.GetString(2), row.GetString(3));

    private static DossierPageDraft DraftPage(DossierPageSnapshot page) => new(page.Id, page.Title, page.Markdown, page.Embeds);

    private sealed record SavedDossier(DossierEntry Entry, string Workspace, string IndexKey, string MainRecordingRevisionId,
        int Sequence, string RequestHash, string ExecutiveSummary);
}
