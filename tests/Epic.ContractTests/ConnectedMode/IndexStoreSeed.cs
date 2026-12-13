using System.Text.Json;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Infra.Sqlite;
using Microsoft.Data.Sqlite;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Writes admitted indexes and uploads as the rows that the SQL store of the Index module commits for them, all in one
/// transaction. The store commits each entry in a transaction of its own, which makes hundreds of entries slow to
/// arrange when other tests load the machine.
/// </summary>
/// <remarks>
/// The rows follow <c>CatalogRowMapper</c> and <c>DocumentRowMapper</c> of <c>Epic.Index.Data.Sql</c>: identities as
/// canonical GUID text, the filename key of <see cref="IndexNameKey"/>, the bytes with their digest and request hash,
/// and the receipt in its stored JSON form. The values come from the domain admission, so a seeded entry keeps the
/// rules that a created one keeps. The connection uses the database policy of production, foreign keys included.
/// </remarks>
internal static class IndexStoreSeed
{
    /// <summary>
    /// Writes the rows of new indexes.
    /// </summary>
    /// <param name="databasePath">The prepared database, whose catalog holds the workspaces of the indexes.</param>
    /// <param name="indexes">Indexes admitted with <see cref="KnowledgeIndex.Create"/>.</param>
    /// <param name="cancellationToken">Cancels the transaction before it commits.</param>
    /// <returns>Completion when every row is committed.</returns>
    internal static async Task IndexesAsync(string databasePath, IEnumerable<KnowledgeIndex> indexes, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(EpicDatabase.ConnectionString(databasePath, SqliteOpenMode.ReadWrite));
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
        foreach (KnowledgeIndex index in indexes)
        {
            await ExecuteAsync(transaction, """
                INSERT INTO Indexes (WorkspaceId, IndexKey, Title, Description) VALUES ($workspace, $key, $title, $description);
                """, new()
            {
                ["$workspace"] = index.WorkspaceId.ToString("D"),
                ["$key"] = index.ShortKey,
                ["$title"] = index.Title,
                ["$description"] = index.Description
            }, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Writes the rows of committed uploads: the document, its bytes and the receipt of its upload.
    /// </summary>
    /// <param name="databasePath">The prepared database, which holds the index and the folder of each upload.</param>
    /// <param name="uploads">Uploads admitted with <see cref="AdmittedUpload.Create"/>, each with its own document identity.</param>
    /// <param name="cancellationToken">Cancels the transaction before it commits.</param>
    /// <returns>Completion when every row is committed.</returns>
    internal static async Task UploadsAsync(string databasePath, IEnumerable<AdmittedUpload> uploads, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(EpicDatabase.ConnectionString(databasePath, SqliteOpenMode.ReadWrite));
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
        foreach ((int row, AdmittedUpload upload) in uploads.Index())
        {
            MarkdownDocument document = upload.Document;
            var receipt = new UploadReceipt(upload.UploadId, upload.Destination, document.Id.Value, upload.FolderId,
                document.OriginalFileName, document.Size);
            await ExecuteAsync(transaction, """
                INSERT INTO IndexDocuments
                    (WorkspaceId, IndexKey, DocumentId, FolderId, OriginalFileName, FileNameKey, Title, Description, Size, Digest)
                    VALUES ($workspace, $key, $document, $folder, $fileName, $fileNameKey, $title, $description, $size, $digest);
                INSERT INTO IndexDocumentPayloads (WorkspaceId, IndexKey, DocumentId, MarkdownBytes)
                    VALUES ($workspace, $key, $document, $bytes);
                INSERT INTO IndexUploadReceipts (UploadId, RequestId, WorkspaceId, IndexKey, DocumentId, RequestHash, ReceiptJson)
                    VALUES ($receiptId, $upload, $workspace, $key, $document, $requestHash, $receipt);
                """, new()
            {
                ["$workspace"] = upload.Destination.WorkspaceId.ToString("D"),
                ["$key"] = upload.Destination.ShortKey,
                ["$document"] = document.Id.Value,
                ["$folder"] = upload.FolderId.ToString("D"),
                ["$fileName"] = document.OriginalFileName,
                ["$fileNameKey"] = IndexNameKey.Write(document.OriginalFileName),
                ["$title"] = document.Title,
                ["$description"] = document.Description,
                ["$size"] = document.Size,
                ["$digest"] = upload.Digest,
                ["$bytes"] = upload.Bytes,
                // The store keys a receipt with an identity of its own, which no read uses. A fixed one per row keeps
                // every run the same.
                ["$receiptId"] = $"30000000-0000-0000-0000-{row:D12}",
                ["$upload"] = upload.UploadId.ToString("D"),
                ["$requestHash"] = upload.RequestHash,
                // The stored form of a receipt has the names of the web defaults, in the order of its members.
                ["$receipt"] = JsonSerializer.Serialize(receipt, JsonSerializerOptions.Web)
            }, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task ExecuteAsync(SqliteTransaction transaction, string sql, Dictionary<string, object> values,
        CancellationToken cancellationToken)
    {
        await using SqliteCommand command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach ((string name, object value) in values)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
