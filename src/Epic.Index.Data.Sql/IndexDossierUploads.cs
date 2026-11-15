using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Epic.Index;
using Epic.Index.Domain;
using Microsoft.Data.Sqlite;

namespace Epic.Index.Data.Sql;

internal sealed partial class SqliteIndexStorageService
{
    /// <inheritdoc/>
    public DossierEntry UploadDossierSource(Guid workspaceId, string shortKey, Guid dossierId, Guid uploadRevisionId,
        Guid? folderId, MarkdownDocument document, byte[] bytes, string? executiveSummary, CancellationToken cancellationToken) => Execute(db =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        using SqliteTransaction transaction = db.BeginTransaction(deferred: false);
        var workspace = GetWorkspaceId(workspaceId);
        var digest = Convert.ToHexString(SHA256.HashData(bytes));
        var request = JsonSerializer.SerializeToUtf8Bytes(new { folderId, document.OriginalFileName, document.Title, digest }, JsonSerializerOptions.Web);
        var requestHash = "upload/" + Convert.ToHexString(SHA256.HashData(request));
        if (executiveSummary is not null)
        {
            requestHash += "/" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(executiveSummary)));
        }

        var revision = uploadRevisionId.ToString("D");

        SavedDossier? replay = FindDossier(db, transaction, workspace, shortKey, dossierId, uploadRevisionId);
        if (replay is not null)
        {
            if (replay.RequestHash != requestHash)
            {
                throw new IndexConflictException("This dossier revision ID was already used for a different request.");
            }

            return replay.Entry;
        }
        if (Read(db, "SELECT 1 FROM IndexDossierRevisions WHERE RevisionId = $revision", row => row.GetInt32(0), transaction,
                ("$revision", revision)).Count != 0)
        {
            throw new IndexConflictException("This dossier revision ID was already used for a different request.");
        }

        SavedDossier head = FindDossier(db, transaction, workspace, shortKey, dossierId, null)
            ?? throw new ArgumentException("This dossier is unavailable in the selected index.");
        var summary = head.ExecutiveSummary;
        if (string.IsNullOrWhiteSpace(summary))
        {
            summary = executiveSummary ?? throw new IndexConflictException("Add an executive summary to upload dossier sources.");
        }
        else if (executiveSummary is not null && summary != executiveSummary)
        {
            throw new IndexConflictException("The dossier already has a different executive summary. Reopen it before uploading.");
        }

        Guid destination = folderId ?? DossierSourceFolder(db, transaction, workspace, shortKey);
        if (!InsertUpload(db, transaction, workspace, shortKey, destination, document, bytes, digest, cancellationToken))
        {
            throw new IndexConflictException("Epic could not reserve a document ID. Retry the upload.");
        }

        var previous = head.Entry.RevisionId.ToString("D");
        Write(db, transaction, """
            INSERT INTO IndexDossierRevisions
                (RevisionId, DossierId, MainRecordingRevisionId, Sequence, Title, Description, ExecutiveSummary, RequestHash, CreatedAtUtc)
            SELECT $revision, DossierId, MainRecordingRevisionId, Sequence + 1, Title, Description, $summary, $hash, $created
            FROM IndexDossierRevisions WHERE RevisionId = $previous
            """, ("$revision", revision), ("$previous", previous), ("$summary", summary), ("$hash", requestHash),
            ("$created", DateTimeOffset.UtcNow.ToString("O")));
        Write(db, transaction, """
            INSERT INTO IndexDossierPageLinks (RevisionId, Position, DossierId, RecordingRevisionId, WhenToRead, ParentPageId)
            SELECT $revision, Position, DossierId, RecordingRevisionId, WhenToRead, ParentPageId
            FROM IndexDossierPageLinks WHERE RevisionId = $previous
            """, ("$revision", revision), ("$previous", previous));
        Write(db, transaction, """
            INSERT INTO IndexDossierSources (RevisionId, WorkspaceId, IndexKey, DocumentId)
            SELECT $revision, WorkspaceId, IndexKey, DocumentId FROM IndexDossierSources WHERE RevisionId = $previous
            UNION ALL SELECT $revision, $workspace, $key, $document
            """, ("$revision", revision), ("$previous", previous), ("$workspace", workspace), ("$key", shortKey),
            ("$document", document.Id.Value));
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
        return head.Entry with { RevisionId = uploadRevisionId };
    });

    private static Guid DossierSourceFolder(SqliteConnection db, SqliteTransaction transaction, string workspace, string shortKey)
    {
        const string name = "Dossier sources";
        var nameKey = name.ToUpperInvariant();
        Write(db, transaction, """
            INSERT INTO IndexFolders (FolderId, WorkspaceId, IndexKey, Name, NameKey)
            VALUES ($folder, $workspace, $key, $name, $nameKey)
            ON CONFLICT (WorkspaceId, IndexKey, NameKey) DO NOTHING
            """, ("$folder", Guid.NewGuid().ToString("D")), ("$workspace", workspace), ("$key", shortKey),
            ("$name", name), ("$nameKey", nameKey));
        return Read(db, """
            SELECT FolderId FROM IndexFolders WHERE WorkspaceId = $workspace AND IndexKey = $key AND NameKey = $nameKey
            """, row => row.GetGuid(0), transaction, ("$workspace", workspace), ("$key", shortKey), ("$nameKey", nameKey)).Single();
    }
}
