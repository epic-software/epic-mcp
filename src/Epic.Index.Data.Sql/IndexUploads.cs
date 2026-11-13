using System.Text.Json;
using Epic.Index.Domain;
using Microsoft.Data.Sqlite;

namespace Epic.Index.Data.Sql;

internal sealed partial class SqliteIndexStorageService
{
    /// <inheritdoc/>
    public UploadStoreResult Upload(AdmittedUpload upload, CancellationToken cancellationToken) => Execute<UploadStoreResult>(db =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        Guid uploadId = upload.UploadId;
        Guid workspaceId = upload.Destination.WorkspaceId;
        var shortKey = upload.Destination.ShortKey;
        Guid folderId = upload.FolderId;
        MarkdownDocument document = upload.Document;
        byte[] bytes = upload.Bytes;
        var workspace = GetWorkspaceId(workspaceId);
        var digest = upload.Digest;
        var requestHash = upload.RequestHash;
        using SqliteTransaction transaction = db.BeginTransaction(deferred: false);
        (string Hash, string Json, string DocumentId) retained = Read(db, """
            SELECT RequestHash, ReceiptJson, DocumentId FROM IndexUploadReceipts WHERE UploadId = $upload
            """, row => (Hash: row.GetString(0), Json: row.GetString(1), DocumentId: row.GetString(2)), transaction, ("$upload", uploadId.ToString("D"))).SingleOrDefault();
        if (retained.Json is not null)
        {
            if (retained.Hash != requestHash)
            {
                throw new InvalidOperationException("This upload ID was already used for a different request.");
            }

            UploadReceipt? replay = JsonSerializer.Deserialize<UploadReceipt>(retained.Json, JsonSerializerOptions.Web);
            if (replay is null || replay.UploadId != uploadId || replay.DocumentId != retained.DocumentId
                || replay.Destination != upload.Destination || replay.FolderId != folderId
                || replay.OriginalFileName != document.OriginalFileName || replay.Size != bytes.Length)
            {
                throw new IndexStorageException("The retained upload receipt is invalid.");
            }

            return new UploadStoreResult.Committed(replay, false);
        }

        if (!InsertUpload(db, transaction, workspace, shortKey, folderId, document, bytes, digest, cancellationToken))
        {
            return new UploadStoreResult.IdentityCollision();
        }

        var saved = new UploadReceipt(uploadId, upload.Destination, document.Id.Value, folderId, document.OriginalFileName, document.Size);
        using Microsoft.Data.Sqlite.SqliteCommand receipt = Command(db, """
            INSERT INTO IndexUploadReceipts (UploadId, WorkspaceId, IndexKey, DocumentId, RequestHash, ReceiptJson)
            VALUES ($upload, $workspace, $key, $document, $hash, $receipt)
            """, ("$upload", uploadId.ToString("D")), ("$workspace", workspace), ("$key", shortKey), ("$document", document.Id.Value),
            ("$hash", requestHash), ("$receipt", JsonSerializer.Serialize(saved, JsonSerializerOptions.Web)));
        receipt.Transaction = transaction;
        receipt.ExecuteNonQuery();
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
        return new UploadStoreResult.Committed(saved, true);
    });
}
