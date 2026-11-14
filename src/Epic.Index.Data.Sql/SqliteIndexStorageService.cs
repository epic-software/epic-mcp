using System.Security.Cryptography;
using System.Text.Json;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Infra.Sqlite;
using Epic.Workspace.Contracts;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Epic.Index.Data.Sql;

/// <summary>
/// Keeps metadata and bytes consistent through SQLite transactions.
/// </summary>
/// <remarks>
/// Each operation opens and disposes its own connection. ReadWrite mode requires an existing database.
/// Multi-query reads use a snapshot; upload metadata and payload writes share a transaction. SQLite
/// and I/O failures are translated to <see cref="IndexStorageException"/>. There is no adapter-level
/// retry for busy databases. Callers must not mutate request buffers during an operation.
/// </remarks>
internal sealed partial class SqliteIndexStorageService(string databasePath, IWorkspaceCatalogQueryService catalog) : IIndexCatalogStore, IIndexDocumentStore, IIndexSummaryStore, IDossierStore
{
    private readonly string _connectionString = EpicDatabase.ConnectionString(databasePath, SqliteOpenMode.ReadWrite);

    /// <inheritdoc/>
    public IndexCatalog Catalog() => Execute(db =>
    {
        using SqliteTransaction snapshot = db.BeginTransaction(deferred: true);
        List<IndexEntry> indexes = Read(db, """
            SELECT WorkspaceId, IndexKey, Title, Description FROM Indexes ORDER BY Title, IndexKey
            """, row => new IndexEntry(row.GetGuid(0), row.GetString(1), row.GetString(2), row.GetString(3)), snapshot);
        List<IndexFolder> folders = Read(db, """
            SELECT FolderId, WorkspaceId, IndexKey, Name FROM IndexFolders ORDER BY Name, FolderId
            """, row => new IndexFolder(row.GetGuid(0), row.GetGuid(1), row.GetString(2), row.GetString(3)), snapshot);
        List<IndexDocument> documents = Read(db, """
            SELECT DocumentId, FolderId, Title, Description, Size, OriginalFileName FROM IndexDocuments
            ORDER BY Title, DocumentId
            """, row => new IndexDocument(row.GetString(0), row.GetGuid(1), row.GetString(2), row.GetString(3),
                row.GetInt64(4), row.GetString(5)), snapshot);
        snapshot.Commit();
        IndexWorkspace[] workspaces = catalog.ListWorkspaces().Select(row => new IndexWorkspace(row.Id, row.Code, row.Name)).ToArray();
        WorkspaceAccess access = catalog.Access;
        if (access.IsRestricted)
        {
            // These rows are not read through the catalog, so the operator's workspace limit is applied here.
            indexes = indexes.Where(index => access.Allows(index.WorkspaceId)).ToList();
            folders = folders.Where(folder => access.Allows(folder.WorkspaceId)).ToList();
            HashSet<Guid> visible = folders.Select(folder => folder.Id).ToHashSet();
            documents = documents.Where(document => visible.Contains(document.FolderId)).ToList();
        }

        return new IndexCatalog(workspaces, indexes, folders, documents);
    });

    /// <inheritdoc/>
    public void CreateIndex(KnowledgeIndex index, CancellationToken cancellationToken) => Execute(db =>
    {
        using SqliteTransaction transaction = db.BeginTransaction(deferred: false);
        var workspace = GetWorkspaceId(index.WorkspaceId);
        using var context = IndexDbContext.Borrow(db, transaction);
        context.Add(new IndexRow(workspace, index.ShortKey, index.Title, index.Description));
        cancellationToken.ThrowIfCancellationRequested();
        var changed = context.SaveChanges();
        transaction.Commit();
        return changed;
    });

    /// <inheritdoc/>
    public Folder CreateFolder(Guid workspaceId, string shortKey, string name) => Execute(db =>
    {
        using SqliteTransaction transaction = db.BeginTransaction(deferred: false);
        var workspace = GetWorkspaceId(workspaceId);
        KnowledgeIndex index = ReadIndex(db, transaction, workspace, shortKey);
        Folder folder = index.CreateFolder(name);
        using var context = IndexDbContext.Borrow(db, transaction);
        context.Add(new IndexFolderRow(folder.Id.ToString("D"), workspace, shortKey, folder.Name, folder.Name.ToUpperInvariant()));
        context.SaveChanges();
        transaction.Commit();
        return folder;
    });

    private static bool InsertUpload(SqliteConnection db, SqliteTransaction transaction, string workspace, string shortKey,
        Guid folderId, MarkdownDocument document, byte[] bytes, string digest, CancellationToken cancellationToken)
    {
        KnowledgeIndex index = ReadIndex(db, transaction, workspace, shortKey);
        if (index.TryRegisterDocument(folderId, document.Id, document.OriginalFileName,
                document.Size, document.Title, document.Description) is null)
        {
            return false;
        }

        using SqliteCommand reserve = Command(db, """
            INSERT INTO IndexDocuments (WorkspaceId, IndexKey, FolderId, DocumentId, OriginalFileName, FileNameKey,
                Title, Description, Size, Digest)
            VALUES ($workspace, $key, $folder, $id, $file, $nameKey, $title, $description, $size, $digest)
            ON CONFLICT (WorkspaceId, IndexKey, DocumentId) DO NOTHING
            """, ("$workspace", workspace), ("$key", shortKey), ("$folder", folderId.ToString("D")),
            ("$id", document.Id.Value), ("$file", document.OriginalFileName), ("$nameKey", document.OriginalFileName.ToUpperInvariant()),
            ("$title", document.Title), ("$description", document.Description), ("$size", document.Size), ("$digest", digest));
        reserve.Transaction = transaction;
        cancellationToken.ThrowIfCancellationRequested();
        if (reserve.ExecuteNonQuery() == 0)
        {
            return false;
        }

        using SqliteCommand save = Command(db, """
            INSERT INTO IndexDocumentPayloads (WorkspaceId, IndexKey, DocumentId, MarkdownBytes)
            VALUES ($workspace, $key, $id, $bytes)
            """, ("$workspace", workspace), ("$key", shortKey), ("$id", document.Id.Value), ("$bytes", bytes));
        save.Transaction = transaction;
        save.ExecuteNonQuery();
        return true;
    }

    /// <inheritdoc/>
    public byte[] ReadDocument(Guid workspaceId, string shortKey, DocumentId id) =>
        Execute(db =>
        {
            using SqliteTransaction snapshot = db.BeginTransaction(deferred: true);
            var bytes = ReadDocument(db, GetWorkspaceId(workspaceId), shortKey, id.Value, snapshot);
            snapshot.Commit();
            return bytes;
        });

    /// <inheritdoc/>
    public byte[] ReadSummarySource(Guid requestId) => Execute(db =>
    {
        using SqliteTransaction snapshot = db.BeginTransaction(deferred: true);
        SummaryRequest request = GetSummaryRequest(db, requestId, snapshot);
        var bytes = ReadDocument(db, request.WorkspaceId, request.IndexKey, request.DocumentId, snapshot);
        snapshot.Commit();
        return bytes;
    });

    private static byte[] ReadDocument(SqliteConnection db, string workspace, string index, string document,
        SqliteTransaction? transaction = null)
    {
        List<(byte[] Bytes, long Size, string Digest)> stored = Read(db, """
            SELECT p.MarkdownBytes, d.Size, d.Digest FROM IndexDocuments d
            JOIN IndexDocumentPayloads p USING (WorkspaceId, IndexKey, DocumentId)
            WHERE d.WorkspaceId = $workspace AND d.IndexKey = $key AND d.DocumentId = $id
            """, row => (Bytes: row.GetFieldValue<byte[]>(0), Size: row.GetInt64(1), Digest: row.GetString(2)),
            transaction, ("$workspace", workspace), ("$key", index), ("$id", document));
        if (stored.Count == 0)
        {
            throw new ArgumentException("The document is unavailable in this index.");
        }

        (byte[]? bytes, long size, string? digest) = stored[0];
        if (bytes.Length != size || bytes.Length > MarkdownDocument.MaximumSize || Convert.ToHexString(SHA256.HashData(bytes)) != digest)
        {
            throw new IndexStorageException("The stored Markdown no longer matches its upload.");
        }

        return bytes;
    }

    /// <inheritdoc/>
    public void ReserveSummary(Guid workspaceId, string shortKey, DocumentId id, IndexSummaryReservation reservation) => Execute(db =>
    {
        using SqliteTransaction transaction = db.BeginTransaction(deferred: false);
        var workspace = GetWorkspaceId(workspaceId);
        using SqliteCommand reserve = Command(db, """
            INSERT INTO IndexSummaryRequests (WorkspaceId, IndexKey, DocumentId, RequestId, SuggestTitle)
            VALUES ($workspace, $key, $document, $request, $suggestTitle)
            ON CONFLICT (WorkspaceId, IndexKey, DocumentId) DO UPDATE SET
                RequestId = excluded.RequestId, SuggestTitle = excluded.SuggestTitle, Completed = 0
            """, ("$workspace", workspace), ("$key", shortKey), ("$document", id.Value),
            ("$request", reservation.RequestId.ToString("D")), ("$suggestTitle", reservation.SuggestTitle));
        reserve.Transaction = transaction;
        var changed = reserve.ExecuteNonQuery();
        transaction.Commit();
        return changed;
    });

    /// <inheritdoc/>
    public IndexSummaryStatus SummaryStatus(Guid requestId) => Execute(db =>
    {
        SummaryRequest request = GetSummaryRequest(db, requestId);
        return new IndexSummaryStatus(request.Completed, request.Title, request.Description);
    });

    /// <inheritdoc/>
    public IndexDocumentSummary CompleteSummary(Guid requestId, IndexSummaryUpdate summary) => Execute(db =>
    {
        using SqliteTransaction transaction = db.BeginTransaction();
        SummaryRequest request = GetSummaryRequest(db, requestId, transaction);
        if (request.Completed)
        {
            return new IndexDocumentSummary(request.Title, request.Description);
        }

        var title = summary.TitleFor(request.SuggestTitle, request.Title);
        using var context = IndexDbContext.Borrow(db, transaction);
        context.Set<IndexDocumentRow>()
            .Where(row => row.WorkspaceId == request.WorkspaceId && row.IndexKey == request.IndexKey && row.DocumentId == request.DocumentId)
            .ExecuteUpdate(set => set.SetProperty(row => row.Description, summary.Description).SetProperty(row => row.Title, title));
        var id = requestId.ToString("D");
        context.Set<IndexSummaryRequestRow>().Where(row => row.RequestId == id)
            .ExecuteUpdate(set => set.SetProperty(row => row.Completed, true));
        transaction.Commit();
        return new IndexDocumentSummary(title, summary.Description);
    });

    private SummaryRequest GetSummaryRequest(SqliteConnection db, Guid requestId, SqliteTransaction? transaction = null)
    {
        SummaryRequest? request = Read(db, """
            SELECT r.WorkspaceId, r.IndexKey, r.DocumentId, r.SuggestTitle, r.Completed, d.Title, d.Description
            FROM IndexSummaryRequests r JOIN IndexDocuments d
              ON d.WorkspaceId = r.WorkspaceId AND d.IndexKey = r.IndexKey AND d.DocumentId = r.DocumentId
            WHERE r.RequestId = $request
            """, row => new SummaryRequest(row.GetString(0), row.GetString(1), row.GetString(2),
                row.GetBoolean(3), row.GetBoolean(4), row.GetString(5), row.GetString(6)),
            transaction, ("$request", requestId.ToString("D"))).SingleOrDefault();
        // A request ID names no workspace, so it must not reach a document outside the operator's limit.
        return request is not null && catalog.Access.Allows(Guid.Parse(request.WorkspaceId)) ? request
            : throw new ArgumentException("The Index summary request is unavailable or superseded.");
    }

    private sealed record SummaryRequest(string WorkspaceId, string IndexKey, string DocumentId,
        bool SuggestTitle, bool Completed, string Title, string Description);

    private T Execute<T>(Func<SqliteConnection, T> operation)
    {
        const int primaryKeyConstraint = 1555;
        const int uniqueConstraint = 2067;
        try
        {
            using var db = new SqliteConnection(_connectionString);
            db.Open();
            return operation(db);
        }
        catch (SqliteException error) when (error.SqliteExtendedErrorCode is primaryKeyConstraint or uniqueConstraint)
        {
            throw new IndexStorageException("That index, folder, or filename already exists.", error);
        }
        catch (Exception error) when (error is SqliteException or IOException or JsonException)
        {
            throw new IndexStorageException("Epic could not access or update the Index database.", error);
        }
        catch (DbUpdateException error) when (error.InnerException is SqliteException sqlite)
        {
            throw new IndexStorageException(sqlite.SqliteExtendedErrorCode is primaryKeyConstraint or uniqueConstraint
                ? "That index, folder, or filename already exists."
                : "Epic could not access or update the Index database.", error);
        }
    }

    private string GetWorkspaceId(Guid id)
    {
        return catalog.FindWorkspace(id)?.Id.ToString("D")
            ?? throw new ArgumentException("Choose a registered Epic workspace.");
    }

    private static List<T> Read<T>(SqliteConnection db, string sql, Func<SqliteDataReader, T> read,
        SqliteTransaction? transaction = null, params (string Name, object Value)[] parameters)
    {
        using SqliteCommand command = Command(db, sql, parameters);
        command.Transaction = transaction;
        using SqliteDataReader reader = command.ExecuteReader();
        var result = new List<T>();
        while (reader.Read())
        {
            result.Add(read(reader));
        }

        return result;
    }

    private static SqliteCommand Command(SqliteConnection db, string sql, params (string Name, object Value)[] parameters)
    {
        SqliteCommand command = db.CreateCommand();
        command.CommandText = sql;
        foreach ((string? name, object? value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return command;
    }
}
