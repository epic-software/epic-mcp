using System.Security.Cryptography;
using System.Text;
using Epic.Infra.Sql;
using Epic.Labs.Index.Domain;
using Microsoft.Data.Sqlite;

namespace Epic.Labs.Index;

/// <summary>
/// Keeps the document and its exact uploaded bytes in one SQLite transaction.
/// </summary>
internal sealed class IndexStore(string databasePath)
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly string connectionString = EpicDatabase.ConnectionString(databasePath, SqliteOpenMode.ReadWrite);

    /// <summary>
    /// Gives the page a consistent view of destinations and completed uploads.
    /// </summary>
    internal object Catalog()
    {
        using var db = Open();
        using var snapshot = db.BeginTransaction(deferred: true);
        var catalog = new
        {
            workspaces = Read(db, "SELECT WorkspaceId, Code, Name FROM Workspaces ORDER BY Name, WorkspaceId", Workspace, snapshot),
            indexes = Read(db, """
                SELECT WorkspaceId, IndexKey, title, description FROM Indexes ORDER BY title, IndexKey
                """, row => new IndexRow(row.GetGuid(0), row.GetString(1), row.GetString(2), row.GetString(3)), snapshot),
            folders = Read(db, """
                SELECT FolderId, WorkspaceId, IndexKey, Name FROM IndexFolders ORDER BY Name, FolderId
                """, row => new FolderRow(row.GetGuid(0), row.GetGuid(1), row.GetString(2), row.GetString(3)), snapshot),
            documents = Read(db, """
                SELECT DocumentId, FolderId, Title, Description, Size, OriginalFileName FROM IndexDocuments
                ORDER BY Title, DocumentId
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
        using var insert = Command(db, """
            INSERT INTO Indexes (WorkspaceId, IndexKey, title, description)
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
            SELECT 1 FROM Indexes WHERE WorkspaceId = $workspace AND IndexKey = $key
            """, ("$workspace", workspace.DatabaseId), ("$key", shortKey));
        if (exists.ExecuteScalar() is null) throw new ArgumentException("Choose an index in this workspace.");

        using var insert = Command(db, """
            INSERT INTO IndexFolders (FolderId, WorkspaceId, IndexKey, name, NameKey)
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
        var bytes = Decode(contentBase64);
        var digest = Convert.ToHexString(SHA256.HashData(bytes));
        using var transaction = db.BeginTransaction();
        using var lookup = Command(db, """
            SELECT 1 FROM IndexFolders WHERE FolderId = $folder AND WorkspaceId = $workspace AND IndexKey = $key
            """, ("$folder", folderId.ToString("D")), ("$workspace", workspace.DatabaseId), ("$key", shortKey));
        lookup.Transaction = transaction;
        if (lookup.ExecuteScalar() is null) throw new ArgumentException("Choose a folder in this index.");

        for (var attempt = 0; attempt < 8; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var document = new MarkdownDocument(DocumentId.New(), fileName, bytes.Length, title, description);
            using var reserve = Command(db, """
                INSERT INTO IndexDocuments (WorkspaceId, IndexKey, FolderId, DocumentId, OriginalFileName, FileNameKey,
                    Title, Description, Size, Digest)
                VALUES ($workspace, $key, $folder, $id, $file, $nameKey, $title, $description, $size, $digest)
                ON CONFLICT (WorkspaceId, IndexKey, DocumentId) DO NOTHING
                """, ("$workspace", workspace.DatabaseId), ("$key", shortKey), ("$folder", folderId.ToString("D")),
                ("$id", document.Id.Value), ("$file", document.OriginalFileName), ("$nameKey", document.OriginalFileName.ToUpperInvariant()),
                ("$title", document.Title), ("$description", document.Description), ("$size", document.Size), ("$digest", digest));
            reserve.Transaction = transaction;
            if (reserve.ExecuteNonQuery() == 0) continue;

            using var save = Command(db, """
                INSERT INTO IndexDocumentPayloads (WorkspaceId, IndexKey, DocumentId, MarkdownBytes)
                VALUES ($workspace, $key, $id, $bytes)
                """, ("$workspace", workspace.DatabaseId), ("$key", shortKey), ("$id", document.Id.Value), ("$bytes", bytes));
            save.Transaction = transaction;
            save.ExecuteNonQuery();
            cancellationToken.ThrowIfCancellationRequested();
            transaction.Commit();
            return new(document.Id.Value, folderId, document.Title, document.Description, document.Size, document.OriginalFileName);
        }

        throw new InvalidOperationException("Epic could not reserve a document ID. Retry the upload.");
    }

    /// <summary>Reads the verified Markdown in the selected workspace index.</summary>
    internal string ReadMarkdown(Guid workspaceId, string shortKey, DocumentId id)
    {
        using var db = Open();
        return ReadMarkdown(db, GetWorkspace(db, workspaceId).DatabaseId, shortKey, id.Value);
    }

    /// <summary>Reads the document bound to the active conversation request.</summary>
    internal string ReadSummary(Guid requestId)
    {
        using var db = Open();
        using var snapshot = db.BeginTransaction(deferred: true);
        var request = GetSummaryRequest(db, requestId, snapshot);
        return ReadMarkdown(db, request.WorkspaceId, request.IndexKey, request.DocumentId, snapshot);
    }

    private static string ReadMarkdown(SqliteConnection db, string workspace, string index, string document,
        SqliteTransaction? transaction = null)
    {
        var stored = Read(db, """
            SELECT p.MarkdownBytes, d.Size, d.Digest FROM IndexDocuments d
            JOIN IndexDocumentPayloads p USING (WorkspaceId, IndexKey, DocumentId)
            WHERE d.WorkspaceId = $workspace AND d.IndexKey = $key AND d.DocumentId = $id
            """, row => (Bytes: row.GetFieldValue<byte[]>(0), Size: row.GetInt64(1), Digest: row.GetString(2)),
            transaction, ("$workspace", workspace), ("$key", index), ("$id", document));
        if (stored.Count == 0) throw new ArgumentException("The document is unavailable in this index.");
        var (bytes, size, digest) = stored[0];
        if (bytes.Length != size || size > MarkdownDocument.MaximumSize || Convert.ToHexString(SHA256.HashData(bytes)) != digest)
            throw new InvalidOperationException("The stored Markdown no longer matches its upload.");

        var markdown = Utf8.GetString(bytes);
        return markdown.StartsWith('\uFEFF') ? markdown[1..] : markdown;
    }

    /// <summary>Binds an agent request to an immutable document identity.</summary>
    internal object RequestSummary(Guid workspaceId, string shortKey, DocumentId id, bool suggestTitle)
    {
        using var db = Open();
        var workspace = GetWorkspace(db, workspaceId);
        _ = ReadMarkdown(db, workspace.DatabaseId, shortKey, id.Value);

        var requestId = Guid.NewGuid();
        using var reserve = Command(db, """
            INSERT INTO IndexSummaryRequests (WorkspaceId, IndexKey, DocumentId, RequestId, SuggestTitle)
            VALUES ($workspace, $key, $document, $request, $suggestTitle)
            ON CONFLICT (WorkspaceId, IndexKey, DocumentId) DO UPDATE SET
                RequestId = excluded.RequestId, SuggestTitle = excluded.SuggestTitle, completed = 0
            """, ("$workspace", workspace.DatabaseId), ("$key", shortKey), ("$document", id.Value),
            ("$request", requestId.ToString("D")), ("$suggestTitle", suggestTitle));
        reserve.ExecuteNonQuery();
        return new { requestId, suggestTitle };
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
            UPDATE IndexDocuments SET description = $description, title = $title
            WHERE WorkspaceId = $workspace AND IndexKey = $key AND DocumentId = $document;
            UPDATE IndexSummaryRequests SET completed = 1 WHERE RequestId = $request;
            """, ("$description", description), ("$title", title), ("$workspace", request.WorkspaceId),
            ("$key", request.IndexKey), ("$document", request.DocumentId), ("$request", requestId.ToString("D")));
        update.Transaction = transaction;
        update.ExecuteNonQuery();
        transaction.Commit();
        return new { title, description };
    }

    private static SummaryRequest GetSummaryRequest(SqliteConnection db, Guid requestId, SqliteTransaction? transaction = null) =>
        Read(db, """
            SELECT r.WorkspaceId, r.IndexKey, r.DocumentId, r.SuggestTitle, r.completed, d.title, d.description
            FROM IndexSummaryRequests r JOIN IndexDocuments d
              ON d.WorkspaceId = r.WorkspaceId AND d.IndexKey = r.IndexKey AND d.DocumentId = r.DocumentId
            WHERE r.RequestId = $request
            """, row => new SummaryRequest(row.GetString(0), row.GetString(1), row.GetString(2),
                row.GetBoolean(3), row.GetBoolean(4), row.GetString(5), row.GetString(6)),
            transaction, ("$request", requestId.ToString("D"))).SingleOrDefault() ??
        throw new ArgumentException("The Index summary request is unavailable or superseded.");

    private sealed record SummaryRequest(string WorkspaceId, string IndexKey, string DocumentId,
        bool SuggestTitle, bool Completed, string Title, string Description);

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
        Read(db, "SELECT WorkspaceId, Code, Name FROM Workspaces WHERE WorkspaceId = $id COLLATE NOCASE", Workspace,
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

    /// <summary>Identifies a workspace-relative index in the UI.</summary>
    internal sealed record IndexRow(Guid WorkspaceId, string ShortKey, string Title, string Description);

    /// <summary>Identifies a flat folder in the UI.</summary>
    internal sealed record FolderRow(Guid Id, Guid WorkspaceId, string IndexKey, string Name);

    /// <summary>Describes a completed upload without exposing its local path.</summary>
    internal sealed record DocumentRow(string Id, Guid FolderId, string Title, string Description, long Size, string OriginalFileName);
}
