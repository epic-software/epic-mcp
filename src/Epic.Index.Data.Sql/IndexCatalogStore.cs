using Epic.Index.Domain;
using Microsoft.Data.Sqlite;

namespace Epic.Index.Data.Sql;

internal sealed partial class SqliteIndexStorageService
{
    private static KnowledgeIndex ReadIndex(SqliteConnection db, SqliteTransaction transaction, string workspace, string shortKey)
    {
        (string Title, string Description) metadata = Read(db, """
            SELECT Title, Description FROM Indexes WHERE WorkspaceId = $workspace AND IndexKey = $key
            """, row => (row.GetString(0), row.GetString(1)), transaction,
            ("$workspace", workspace), ("$key", shortKey)).SingleOrDefault();
        if (metadata.Title is null)
        {
            throw new ArgumentException("Choose an index in this workspace.");
        }

        ILookup<Guid, MarkdownDocument> documents = Read(db, """
            SELECT FolderId, DocumentId, OriginalFileName, Size, Title, Description FROM IndexDocuments
            WHERE WorkspaceId = $workspace AND IndexKey = $key
            """, row => (FolderId: row.GetGuid(0), Document: MarkdownDocument.Create(
                new DocumentId(row.GetString(1)), row.GetString(2), row.GetInt64(3), row.GetString(4), row.GetString(5))),
            transaction, ("$workspace", workspace), ("$key", shortKey))
            .ToLookup(item => item.FolderId, item => item.Document);
        List<Folder> folders = Read(db, """
            SELECT FolderId, Name FROM IndexFolders WHERE WorkspaceId = $workspace AND IndexKey = $key
            """, row => Folder.Restore(row.GetGuid(0), row.GetString(1), documents[row.GetGuid(0)]),
            transaction, ("$workspace", workspace), ("$key", shortKey));
        List<Guid> dossiers = Read(db, """
            SELECT DossierId FROM IndexDossiers WHERE WorkspaceId = $workspace AND IndexKey = $key
            """, row => row.GetGuid(0), transaction, ("$workspace", workspace), ("$key", shortKey));
        return KnowledgeIndex.Restore(Guid.Parse(workspace), shortKey, metadata.Title, metadata.Description, folders, dossiers);
    }
}
