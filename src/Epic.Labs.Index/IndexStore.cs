using System.Security.Cryptography;
using System.Text;
using Epic.Labs.Index.Domain;
using Microsoft.Data.Sqlite;

namespace Epic.Labs.Index;

/// <summary>
/// Publishes metadata only after the corresponding Markdown file is present.
/// </summary>
internal sealed class IndexStore(string databasePath, UploadStorage storage)
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly string connectionString = new SqliteConnectionStringBuilder
    {
        DataSource = databasePath, Mode = SqliteOpenMode.ReadWrite, Pooling = false, ForeignKeys = true
    }.ToString();

    /// <summary>
    /// Installs module-owned tables and reconciles uploads interrupted by a prior host process.
    /// </summary>
    internal void Initialize(CancellationToken cancellationToken)
    {
        using var db = Open();
        using var schema = Command(db, """
            CREATE TABLE IF NOT EXISTS index_catalog (
                workspace_id TEXT NOT NULL REFERENCES epic_workspaces(id),
                short_key TEXT NOT NULL, title TEXT NOT NULL, description TEXT NOT NULL,
                PRIMARY KEY (workspace_id, short_key)
            );
            CREATE TABLE IF NOT EXISTS index_folders (
                id TEXT NOT NULL PRIMARY KEY, workspace_id TEXT NOT NULL, index_key TEXT NOT NULL,
                name TEXT NOT NULL, name_key TEXT NOT NULL,
                FOREIGN KEY (workspace_id, index_key) REFERENCES index_catalog(workspace_id, short_key),
                UNIQUE (workspace_id, index_key, name_key), UNIQUE (workspace_id, index_key, id)
            );
            CREATE TABLE IF NOT EXISTS index_documents (
                workspace_id TEXT NOT NULL, index_key TEXT NOT NULL, folder_id TEXT NOT NULL,
                id TEXT NOT NULL, original_file_name TEXT NOT NULL, file_name_key TEXT NOT NULL,
                title TEXT NOT NULL, description TEXT NOT NULL, size INTEGER NOT NULL, digest TEXT NOT NULL,
                ready INTEGER NOT NULL DEFAULT 0 CHECK (ready IN (0, 1)),
                PRIMARY KEY (workspace_id, index_key, id), UNIQUE (folder_id, file_name_key),
                FOREIGN KEY (workspace_id, index_key, folder_id) REFERENCES index_folders(workspace_id, index_key, id)
            );
            CREATE TABLE IF NOT EXISTS index_summary_requests (
                workspace_id TEXT NOT NULL, index_key TEXT NOT NULL, document_id TEXT NOT NULL,
                request_id TEXT NOT NULL UNIQUE, suggest_title INTEGER NOT NULL, completed INTEGER NOT NULL DEFAULT 0,
                PRIMARY KEY (workspace_id, index_key, document_id),
                FOREIGN KEY (workspace_id, index_key, document_id) REFERENCES index_documents(workspace_id, index_key, id)
            );
            """);
        schema.ExecuteNonQuery();

        var workspaces = Read(db, """
            SELECT w.id, w.code, w.name FROM epic_workspaces w
            WHERE EXISTS (SELECT 1 FROM index_documents d WHERE d.workspace_id = w.id AND d.ready = 0)
            """, Workspace);
        foreach (var workspace in workspaces)
        {
            using var lease = storage.Acquire(workspace.Id, workspace.Code, cancellationToken);
            Recover(db, workspace);
        }
    }

    /// <summary>
    /// Gives the page a consistent view of destinations and completed uploads.
    /// </summary>
    internal object Catalog()
    {
        using var db = Open();
        using var snapshot = db.BeginTransaction(deferred: true);
        var catalog = new
        {
            workspaces = Read(db, "SELECT id, code, name FROM epic_workspaces ORDER BY name, id", Workspace, snapshot),
            indexes = Read(db, """
                SELECT workspace_id, short_key, title, description FROM index_catalog ORDER BY title, short_key
                """, row => new IndexRow(row.GetGuid(0), row.GetString(1), row.GetString(2), row.GetString(3)), snapshot),
            folders = Read(db, """
                SELECT id, workspace_id, index_key, name FROM index_folders ORDER BY name, id
                """, row => new FolderRow(row.GetGuid(0), row.GetGuid(1), row.GetString(2), row.GetString(3)), snapshot),
            documents = Read(db, """
                SELECT id, folder_id, title, description, size, original_file_name FROM index_documents
                WHERE ready = 1 ORDER BY title, id
                """, row => new DocumentRow(row.GetString(0), row.GetGuid(1), row.GetString(2), row.GetString(3),
                    row.GetInt64(4), row.GetString(5)), snapshot)
        };
        snapshot.Commit();
        return catalog;
    }

    /// <summary>
    /// Creates an index for a workspace already registered in Epic.
    /// </summary>
    internal IndexRow CreateIndex(Guid workspaceId, string shortKey, string title, string description,
        CancellationToken cancellationToken)
    {
        var index = new KnowledgeIndex(workspaceId, shortKey, title, description);
        using var db = Open();
        var workspace = GetWorkspace(db, workspaceId);
        storage.ValidateFolder(workspace.Code, shortKey, "a");
        using var lease = storage.Acquire(workspace.Id, workspace.Code, cancellationToken);
        using var insert = Command(db, """
            INSERT INTO index_catalog (workspace_id, short_key, title, description)
            VALUES ($workspace, $key, $title, $description)
            """, ("$workspace", workspace.DatabaseId), ("$key", index.ShortKey), ("$title", index.Title),
            ("$description", index.Description));
        insert.ExecuteNonQuery();
        return new(workspaceId, index.ShortKey, index.Title, index.Description);
    }

    /// <summary>
    /// Registers a folder only when its destination fits the configured root.
    /// </summary>
    internal FolderRow CreateFolder(Guid workspaceId, string shortKey, string name)
    {
        using var db = Open();
        var workspace = GetWorkspace(db, workspaceId);
        var index = new KnowledgeIndex(workspaceId, shortKey, shortKey, "");
        var folder = index.CreateFolder(name);
        using var exists = Command(db, """
            SELECT 1 FROM index_catalog WHERE workspace_id = $workspace AND short_key = $key
            """, ("$workspace", workspace.DatabaseId), ("$key", shortKey));
        if (exists.ExecuteScalar() is null) throw new ArgumentException("Choose an index in this workspace.");

        storage.ValidateFolder(workspace.Code, shortKey, folder.Name);
        using var insert = Command(db, """
            INSERT INTO index_folders (id, workspace_id, index_key, name, name_key)
            VALUES ($id, $workspace, $key, $name, $nameKey)
            """, ("$id", folder.Id.ToString("D")), ("$workspace", workspace.DatabaseId), ("$key", shortKey),
            ("$name", folder.Name), ("$nameKey", folder.Name.ToUpperInvariant()));
        insert.ExecuteNonQuery();
        return new(folder.Id, workspaceId, shortKey, folder.Name);
    }

    /// <summary>
    /// Validates bytes, reserves a short ID, and promotes the file before publishing its metadata.
    /// </summary>
    internal DocumentRow Upload(Guid workspaceId, string shortKey, Guid folderId, string fileName, string contentBase64,
        string? title, string? description, CancellationToken cancellationToken)
    {
        using var db = Open();
        var workspace = GetWorkspace(db, workspaceId);
        using var lookup = Command(db, """
            SELECT name FROM index_folders WHERE id = $folder AND workspace_id = $workspace AND index_key = $key
            """, ("$folder", folderId.ToString("D")), ("$workspace", workspace.DatabaseId), ("$key", shortKey));
        var folder = lookup.ExecuteScalar() as string ?? throw new ArgumentException("Choose a folder in this index.");

        var bytes = Decode(contentBase64);
        var digest = Convert.ToHexString(SHA256.HashData(bytes));
        using var lease = storage.Acquire(workspace.Id, workspace.Code, cancellationToken);
        Recover(db, workspace);
        for (var attempt = 0; attempt < 8; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var document = new MarkdownDocument(DocumentId.New(), fileName, bytes.Length, title, description);
            var (staged, final) = storage.Paths(workspace.Code, shortKey, folder, document.Id, create: true);
            if (File.Exists(staged) || File.Exists(final) || Directory.Exists(staged) || Directory.Exists(final)) continue;

            using var reserve = Command(db, """
                INSERT INTO index_documents (workspace_id, index_key, folder_id, id, original_file_name, file_name_key,
                    title, description, size, digest)
                VALUES ($workspace, $key, $folder, $id, $file, $nameKey, $title, $description, $size, $digest)
                ON CONFLICT (workspace_id, index_key, id) DO NOTHING
                """, ("$workspace", workspace.DatabaseId), ("$key", shortKey), ("$folder", folderId.ToString("D")),
                ("$id", document.Id.Value), ("$file", document.OriginalFileName), ("$nameKey", document.OriginalFileName.ToUpperInvariant()),
                ("$title", document.Title), ("$description", document.Description), ("$size", document.Size), ("$digest", digest));
            if (reserve.ExecuteNonQuery() == 0) continue;

            using (var file = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(bytes);
                file.Flush(flushToDisk: true);
            }
            File.Move(staged, final);
            Complete(db, workspace.DatabaseId, shortKey, document.Id.Value, ready: true);
            return new(document.Id.Value, folderId, document.Title, document.Description, document.Size, document.OriginalFileName);
        }

        throw new InvalidOperationException("Epic could not reserve a document ID. Retry the upload.");
    }

    /// <summary>
    /// Reads only published files in the selected workspace index.
    /// </summary>
    internal string ReadMarkdown(Guid workspaceId, string shortKey, DocumentId id)
    {
        using var db = Open();
        var workspace = GetWorkspace(db, workspaceId);
        var (folder, size, digest) = StoredDocument(db, workspace.DatabaseId, shortKey, id);
        var (_, path) = storage.Paths(workspace.Code, shortKey, folder, id, create: false);
        using var stream = File.OpenRead(path);
        if (stream.Length != size || size > MarkdownDocument.MaximumSize)
            throw new InvalidOperationException("The stored Markdown file no longer matches its upload.");
        var bytes = new byte[(int)size];
        stream.ReadExactly(bytes);
        if (Convert.ToHexString(SHA256.HashData(bytes)) != digest)
            throw new InvalidOperationException("The stored Markdown file no longer matches its upload.");

        var markdown = Utf8.GetString(bytes);
        return markdown.StartsWith('\uFEFF') ? markdown[1..] : markdown;
    }

    /// <summary>
    /// Binds an agent request to a ready document and supplies its verified local path.
    /// </summary>
    internal object RequestSummary(Guid workspaceId, string shortKey, DocumentId id, bool suggestTitle)
    {
        using var db = Open();
        var workspace = GetWorkspace(db, workspaceId);
        var (folder, size, digest) = StoredDocument(db, workspace.DatabaseId, shortKey, id);
        var (_, path) = storage.Paths(workspace.Code, shortKey, folder, id, create: false);
        if (!UploadStorage.Matches(path, size, digest))
            throw new InvalidOperationException("The stored Markdown file no longer matches its upload.");

        var requestId = Guid.NewGuid();
        using var reserve = Command(db, """
            INSERT INTO index_summary_requests (workspace_id, index_key, document_id, request_id, suggest_title)
            VALUES ($workspace, $key, $document, $request, $suggestTitle)
            ON CONFLICT (workspace_id, index_key, document_id) DO UPDATE SET
                request_id = excluded.request_id, suggest_title = excluded.suggest_title, completed = 0
            """, ("$workspace", workspace.DatabaseId), ("$key", shortKey), ("$document", id.Value),
            ("$request", requestId.ToString("D")), ("$suggestTitle", suggestTitle));
        reserve.ExecuteNonQuery();
        return new { requestId, path, suggestTitle };
    }

    /// <summary>
    /// Reports completion independently of conversation message delivery.
    /// </summary>
    internal object SummaryStatus(Guid requestId)
    {
        using var db = Open();
        var request = GetSummaryRequest(db, requestId);
        return new { request.Completed, request.Title, request.Description };
    }

    /// <summary>
    /// Completes a reserved summary without accepting a caller-selected document or path.
    /// </summary>
    internal object SaveSummary(Guid requestId, string[] sentences, string? suggestedTitle)
    {
        if (sentences is null || sentences.Length is < 1 or > 3 || sentences.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Provide one to three summary sentences.", nameof(sentences));

        var description = string.Join(" ", sentences.Select(sentence => sentence.Trim()));
        if (description.Length > 700) throw new ArgumentException("The summary exceeds 700 characters.", nameof(sentences));
        suggestedTitle = suggestedTitle?.Trim();
        if (suggestedTitle?.Length > 150) throw new ArgumentException("The suggested title exceeds 150 characters.", nameof(suggestedTitle));

        using var db = Open();
        using var transaction = db.BeginTransaction();
        var request = GetSummaryRequest(db, requestId, transaction);
        if (request.Completed) return new { request.Title, request.Description };

        var title = request.SuggestTitle && !string.IsNullOrWhiteSpace(suggestedTitle) ? suggestedTitle : request.Title;
        using var update = Command(db, """
            UPDATE index_documents SET description = $description, title = $title
            WHERE workspace_id = $workspace AND index_key = $key AND id = $document AND ready = 1;
            UPDATE index_summary_requests SET completed = 1 WHERE request_id = $request;
            """, ("$description", description), ("$title", title), ("$workspace", request.WorkspaceId),
            ("$key", request.IndexKey), ("$document", request.DocumentId), ("$request", requestId.ToString("D")));
        update.Transaction = transaction;
        update.ExecuteNonQuery();
        transaction.Commit();
        return new { title, description };
    }

    private static (string Folder, long Size, string Digest) StoredDocument(SqliteConnection db, string workspace, string shortKey, DocumentId id)
    {
        var document = Read(db, """
            SELECT f.name, d.size, d.digest
            FROM index_documents d JOIN index_folders f ON f.id = d.folder_id
            WHERE d.workspace_id = $workspace AND d.index_key = $key AND d.id = $id AND d.ready = 1
            """, row => (row.GetString(0), row.GetInt64(1), row.GetString(2)),
            null, ("$workspace", workspace), ("$key", shortKey), ("$id", id.Value));
        if (document.Count == 0) throw new ArgumentException("The document is unavailable in this index.");
        return document[0];
    }

    private static SummaryRequest GetSummaryRequest(SqliteConnection db, Guid requestId, SqliteTransaction? transaction = null) =>
        Read(db, """
            SELECT r.workspace_id, r.index_key, r.document_id, r.suggest_title, r.completed, d.title, d.description
            FROM index_summary_requests r JOIN index_documents d
              ON d.workspace_id = r.workspace_id AND d.index_key = r.index_key AND d.id = r.document_id
            WHERE r.request_id = $request AND d.ready = 1
            """, row => new SummaryRequest(row.GetString(0), row.GetString(1), row.GetString(2),
                row.GetBoolean(3), row.GetBoolean(4), row.GetString(5), row.GetString(6)),
            transaction, ("$request", requestId.ToString("D"))).SingleOrDefault() ??
        throw new ArgumentException("The Index summary request is unavailable or superseded.");

    private sealed record SummaryRequest(string WorkspaceId, string IndexKey, string DocumentId,
        bool SuggestTitle, bool Completed, string Title, string Description);

    private void Recover(SqliteConnection db, WorkspaceRow workspace)
    {
        var pending = Read(db, """
            SELECT d.index_key, f.name, d.id, d.size, d.digest
            FROM index_documents d JOIN index_folders f ON f.id = d.folder_id
            WHERE d.workspace_id = $workspace AND d.ready = 0
            """, row => new PendingUpload(row.GetString(0), row.GetString(1), new DocumentId(row.GetString(2)),
                row.GetInt64(3), row.GetString(4)), null, ("$workspace", workspace.DatabaseId));
        foreach (var item in pending)
        {
            var (staged, final) = storage.Paths(workspace.Code, item.IndexKey, item.FolderName, item.Id, create: false);
            var hasStaged = File.Exists(staged);
            var hasFinal = File.Exists(final);
            var ready = !hasStaged && hasFinal && UploadStorage.Matches(final, item.Size, item.Digest);
            if (hasStaged && !hasFinal && !Directory.Exists(final) && UploadStorage.Matches(staged, item.Size, item.Digest))
            {
                File.Move(staged, final);
                ready = true;
            }
            else if (hasStaged)
            {
                File.Delete(staged);
            }

            Complete(db, workspace.DatabaseId, item.IndexKey, item.Id.Value, ready);
        }
    }

    private static void Complete(SqliteConnection db, string workspace, string key, string id, bool ready)
    {
        using var command = Command(db,
            (ready ? "UPDATE index_documents SET ready = 1" : "DELETE FROM index_documents") +
            " WHERE workspace_id = $workspace AND index_key = $key AND id = $id AND ready = 0",
            ("$workspace", workspace), ("$key", key), ("$id", id));
        command.ExecuteNonQuery();
    }

    private static byte[] Decode(string encoded)
    {
        ArgumentNullException.ThrowIfNull(encoded);
        if (encoded.Length > ((MarkdownDocument.MaximumSize + 2) / 3) * 4)
            throw new ArgumentException("Markdown uploads are limited to 10 MiB.");

        var bytes = Convert.FromBase64String(encoded);
        if (bytes.Length > MarkdownDocument.MaximumSize)
            throw new ArgumentException("Markdown uploads are limited to 10 MiB.");

        try { Utf8.GetCharCount(bytes); }
        catch (DecoderFallbackException) { throw new ArgumentException("The Markdown file must contain valid UTF-8."); }
        return bytes;
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(connectionString);
        try
        {
            db.Open();
            return db;
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    private static WorkspaceRow GetWorkspace(SqliteConnection db, Guid id) =>
        Read(db, "SELECT id, code, name FROM epic_workspaces WHERE id = $id COLLATE NOCASE", Workspace,
            null, ("$id", id.ToString("D"))).SingleOrDefault() ??
        throw new ArgumentException("Choose a registered Epic workspace.");

    private static WorkspaceRow Workspace(SqliteDataReader row) => new(row.GetGuid(0), row.GetString(1), row.GetString(2))
    {
        DatabaseId = row.GetString(0)
    };

    private static List<T> Read<T>(SqliteConnection db, string sql, Func<SqliteDataReader, T> read,
        SqliteTransaction? transaction = null, params (string Name, object Value)[] parameters)
    {
        using var command = Command(db, sql, parameters);
        command.Transaction = transaction;
        using var reader = command.ExecuteReader();
        var result = new List<T>();
        while (reader.Read()) result.Add(read(reader));
        return result;
    }

    private static SqliteCommand Command(SqliteConnection db, string sql, params (string Name, object Value)[] parameters)
    {
        var command = db.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        return command;
    }

    private sealed record WorkspaceRow(Guid Id, string Code, string Name)
    {
        internal string DatabaseId { get; init; } = Id.ToString("D");
    }

    private sealed record PendingUpload(string IndexKey, string FolderName, DocumentId Id, long Size, string Digest);

    /// <summary>Identifies a workspace-relative index in the UI.</summary>
    internal sealed record IndexRow(Guid WorkspaceId, string ShortKey, string Title, string Description);

    /// <summary>Identifies a flat folder in the UI.</summary>
    internal sealed record FolderRow(Guid Id, Guid WorkspaceId, string IndexKey, string Name);

    /// <summary>Describes a completed upload without exposing its local path.</summary>
    internal sealed record DocumentRow(string Id, Guid FolderId, string Title, string Description, long Size, string OriginalFileName);
}
