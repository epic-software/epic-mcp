using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Epic.Infra.Sqlite;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;
using Microsoft.Data.Sqlite;

namespace Epic.Database.Maintenance;

/// <summary>
/// Uses a shared SQLite writer for the complete purge, including data owned by disabled module surfaces.
/// </summary>
internal sealed class SqliteWorkspaceDeletionStore(string databasePath, WorkspaceAccess access, TimeProvider clock) : IWorkspaceDeletionStore
{
    /// <inheritdoc/>
    public IDisposable Acquire()
    {
        try
        {
            // The held handle is released by the OS if a host dies between SQLite and filesystem commits.
            return File.Open(databasePath + ".workspace-delete-lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            throw Conflict("Another workspace deletion or recovery is running. Try again when it finishes.");
        }
    }

    /// <inheritdoc/>
    public WorkspaceDeletionSnapshot? Snapshot(Guid workspaceId, CancellationToken cancellationToken) =>
        access.Allows(workspaceId) ? Execute(false, transaction => ReadSnapshot(transaction, workspaceId, cancellationToken)) : null;

    /// <inheritdoc/>
    public WorkspaceDeletionJournal[] Pending() => Execute(false, transaction =>
    {
        using SqliteCommand command = Command(transaction, """
            SELECT WorkspaceId, OperationId, Folder, LayoutIdentity, RequiresCheckout, Phase, Moves
            FROM WorkspaceDeletionOperations WHERE OrganizationId = $organization ORDER BY WorkspaceId;
            """);
        using SqliteDataReader reader = command.ExecuteReader();
        var journals = new List<WorkspaceDeletionJournal>();
        while (reader.Read())
        {
            Guid workspaceId = reader.GetGuid(0);
            if (access.Allows(workspaceId))
            {
                journals.Add(new(workspaceId, reader.GetGuid(1), OptionalText(reader, 2), OptionalText(reader, 3), reader.GetBoolean(4),
                    reader.GetInt32(5) == WorkspaceDeletionSchema.Committed,
                    JsonSerializer.Deserialize<CheckoutDeletionIntent[]>(reader.GetString(6)) ?? throw new JsonException()));
            }
        }
        return journals.ToArray();
    });

    /// <inheritdoc/>
    public void Begin(WorkspaceDeletionSnapshot snapshot, WorkspaceDeletionJournal journal, CancellationToken cancellationToken) =>
        Execute(true, transaction =>
        {
            DemandScope(journal.WorkspaceId);
            WorkspaceDeletionSnapshot? current = ReadSnapshot(transaction, journal.WorkspaceId, cancellationToken);
            if (current?.Blocker is { } blocker)
            {
                throw Conflict(blocker);
            }
            if (current is null || !string.Equals(current.Fingerprint, snapshot.Fingerprint, StringComparison.Ordinal))
            {
                throw Conflict("The workspace data changed after the preview.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            using SqliteCommand command = JournalCommand(transaction, journal, """
                INSERT INTO WorkspaceDeletionOperations
                    (WorkspaceId, OrganizationId, OperationId, Folder, LayoutIdentity, RequiresCheckout, Phase, Moves)
                VALUES ($workspace, $organization, $operation, $folder, $layout, $checkout, 0, '[]');
                """);
            command.Parameters.AddWithValue("$folder", (object?)journal.Folder ?? DBNull.Value);
            command.Parameters.AddWithValue("$layout", (object?)journal.LayoutIdentity ?? DBNull.Value);
            command.Parameters.AddWithValue("$checkout", journal.RequiresCheckout);
            return command.ExecuteNonQuery();
        });

    /// <inheritdoc/>
    public void RetainMoves(WorkspaceDeletionJournal journal) => Execute(true, transaction =>
    {
        using SqliteCommand command = JournalCommand(transaction, journal, """
            UPDATE WorkspaceDeletionOperations SET Moves = $moves
            WHERE WorkspaceId = $workspace AND OrganizationId = $organization AND OperationId = $operation AND Phase = 0;
            """);
        command.Parameters.AddWithValue("$moves", JsonSerializer.Serialize(journal.Moves));
        RequireOne(command);
        return true;
    });

    /// <inheritdoc/>
    public void Purge(WorkspaceDeletionJournal journal, CancellationToken cancellationToken) => Execute(true, transaction =>
    {
        using (SqliteCommand admit = JournalCommand(transaction, journal, """
            UPDATE WorkspaceDeletionOperations SET Phase = $purging
            WHERE WorkspaceId = $workspace AND OrganizationId = $organization AND OperationId = $operation AND Phase = 0;
            """))
        {
            admit.Parameters.AddWithValue("$purging", WorkspaceDeletionSchema.Purging);
            RequireOne(admit);
        }

        // SQLite checks the final tree, so deleting a parent flow and its children works in either row order.
        using (SqliteCommand defer = Command(transaction, "PRAGMA defer_foreign_keys = ON;"))
        {
            defer.ExecuteNonQuery();
        }
        foreach (WorkspaceDeletionSchema.OwnedTable table in WorkspaceDeletionSchema.Tables)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using SqliteCommand command = Command(transaction,
                $"""DELETE FROM "{table.Name}" AS owned WHERE {table.Owner("owned")} = $workspace;""", journal.WorkspaceId);
            command.ExecuteNonQuery();
        }

        using SqliteCommand commit = JournalCommand(transaction, journal, """
            UPDATE WorkspaceDeletionOperations SET Phase = $committed
            WHERE WorkspaceId = $workspace AND OrganizationId = $organization AND OperationId = $operation AND Phase = $purging;
            """);
        commit.Parameters.AddWithValue("$committed", WorkspaceDeletionSchema.Committed);
        commit.Parameters.AddWithValue("$purging", WorkspaceDeletionSchema.Purging);
        RequireOne(commit);
        cancellationToken.ThrowIfCancellationRequested();
        return true;
    });

    /// <inheritdoc/>
    public void Forget(WorkspaceDeletionJournal journal) => Execute(true, transaction =>
    {
        using SqliteCommand command = JournalCommand(transaction, journal, """
            DELETE FROM WorkspaceDeletionOperations
            WHERE WorkspaceId = $workspace AND OrganizationId = $organization AND OperationId = $operation AND Phase = $phase;
            """);
        command.Parameters.AddWithValue("$phase", journal.Committed ? WorkspaceDeletionSchema.Committed : WorkspaceDeletionSchema.Staging);
        RequireOne(command);
        return true;
    });

    private WorkspaceDeletionSnapshot? ReadSnapshot(SqliteTransaction transaction, Guid workspaceId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string name;
        string? folder;
        using (SqliteCommand command = Command(transaction, """
            SELECT Name, Folder FROM Workspaces WHERE WorkspaceId = $workspace AND OrganizationId = $organization;
            """, workspaceId))
        using (SqliteDataReader reader = command.ExecuteReader())
        {
            if (!reader.Read())
            {
                return null;
            }

            name = reader.GetString(0);
            folder = OptionalText(reader, 1);
        }

        string? blocker = Blocker(transaction, workspaceId);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        IReadOnlyDictionary<string, long> counts = blocker is null ? Fingerprint(transaction, workspaceId, hash, cancellationToken)
            : new Dictionary<string, long>();

        using SqliteCommand checkouts = Command(transaction, """
            SELECT CheckoutName FROM WorkspaceRepositories
            WHERE WorkspaceId = $workspace AND OrganizationId = $organization AND CheckoutPath IS NULL
            ORDER BY CheckoutNameKey;
            """, workspaceId);
        using SqliteDataReader names = checkouts.ExecuteReader();
        var checkoutNames = new List<string>();
        while (names.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            checkoutNames.Add(names.GetString(0));
        }

        return new(workspaceId, name, folder, checkoutNames.ToArray(), counts, Convert.ToHexStringLower(hash.GetHashAndReset()), blocker);
    }

    private string? Blocker(SqliteTransaction transaction, Guid workspaceId)
    {
        using SqliteCommand command = Command(transaction, """
            SELECT CASE
                WHEN EXISTS (SELECT 1 FROM WorkspaceDeletionOperations WHERE WorkspaceId = $workspace)
                    THEN 'A deletion already holds this workspace.'
                WHEN EXISTS (SELECT 1 FROM WorkspaceCheckoutDeletions WHERE WorkspaceId = $workspace)
                  OR EXISTS (SELECT 1 FROM WorkspaceCheckoutLinks WHERE WorkspaceId = $workspace)
                    THEN 'Finish checkout recovery before deleting the workspace.'
                WHEN EXISTS (SELECT 1 FROM WorkspaceCheckoutOperations WHERE WorkspaceId = $workspace
                             AND ((Failure IS NULL AND HeartbeatUtc >= $cutoff) OR (Folder IS NOT NULL AND Kind IN ('Link', 'Clone'))))
                    THEN 'Finish or recover checkout operations before deleting the workspace.'
                WHEN EXISTS (SELECT 1 FROM FindingCommentPublications p JOIN Findings f USING (FindingId)
                             JOIN Repositories r USING (RepositoryId) WHERE r.OwnerWorkspaceId = $workspace AND p.Status = 'Uncertain')
                  OR EXISTS (SELECT 1 FROM FindingIssuePublications p JOIN Findings f USING (FindingId)
                             JOIN Repositories r USING (RepositoryId) WHERE r.OwnerWorkspaceId = $workspace AND p.Status = 'Uncertain')
                    THEN 'Resolve pending review publications before deleting the workspace.'
            END;
            """, workspaceId);
        command.Parameters.AddWithValue("$cutoff", (clock.GetUtcNow() - CheckoutOperation.Lease).UtcTicks);
        return command.ExecuteScalar() as string;
    }

    private static Dictionary<string, long> Fingerprint(SqliteTransaction transaction, Guid workspaceId, IncrementalHash hash,
        CancellationToken cancellationToken)
    {
        var counts = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (WorkspaceDeletionSchema.OwnedTable table in WorkspaceDeletionSchema.Tables)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using SqliteCommand command = Command(transaction,
                $"""SELECT owned.* FROM "{table.Name}" AS owned WHERE {table.Owner("owned")} = $workspace ORDER BY owned.rowid;""", workspaceId);
            using SqliteDataReader reader = command.ExecuteReader();
            Append(hash, Encoding.UTF8.GetBytes(table.Name));
            long count = 0;
            while (reader.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();
                for (int field = 0; field < reader.FieldCount; field++)
                {
                    AppendValue(hash, reader.GetValue(field));
                }
                count++;
            }

            if (count != 0)
            {
                counts.Add(table.Name, count);
            }
        }
        return counts;
    }

    private static void AppendValue(IncrementalHash hash, object value)
    {
        switch (value)
        {
            case DBNull:
                hash.AppendData([0]);
                break;
            case long number:
                hash.AppendData([1]);
                Append(hash, BitConverter.GetBytes(number));
                break;
            case double number:
                hash.AppendData([2]);
                Append(hash, BitConverter.GetBytes(number));
                break;
            case string text:
                hash.AppendData([3]);
                Append(hash, Encoding.UTF8.GetBytes(text));
                break;
            case byte[] blob:
                hash.AppendData([4]);
                Append(hash, blob);
                break;
            default:
                throw new InvalidDataException("A workspace record has an unknown SQLite value type.");
        }
    }

    private static void Append(IncrementalHash hash, byte[] bytes)
    {
        hash.AppendData(BitConverter.GetBytes(bytes.Length));
        hash.AppendData(bytes);
    }

    private T Execute<T>(bool write, Func<SqliteTransaction, T> operation)
    {
        bool committing = false;
        try
        {
            using var connection = new SqliteConnection(EpicDatabase.ConnectionString(databasePath, write ? SqliteOpenMode.ReadWrite : SqliteOpenMode.ReadOnly));
            connection.Open();
            using SqliteTransaction transaction = connection.BeginTransaction(deferred: !write);
            T result = operation(transaction);
            if (write)
            {
                committing = true;
                transaction.Commit();
            }

            return result;
        }
        catch (Exception error) when (error is SqliteException or IOException or JsonException)
        {
            throw new WorkspaceStorageException(committing, error, readFailure: !write);
        }
    }

    private SqliteCommand JournalCommand(SqliteTransaction transaction, WorkspaceDeletionJournal journal, string sql)
    {
        DemandScope(journal.WorkspaceId);
        SqliteCommand command = Command(transaction, sql, journal.WorkspaceId);
        command.Parameters.AddWithValue("$operation", journal.OperationId.ToString("D"));
        return command;
    }

    private void DemandScope(Guid workspaceId)
    {
        if (!access.Allows(workspaceId))
        {
            throw new WorkspaceDeletionException(WorkspaceDeletionFailure.Unavailable, "This workspace is not available on this Epic host.");
        }
    }

    private static SqliteCommand Command(SqliteTransaction transaction, string sql, Guid? workspaceId = null)
    {
        SqliteCommand command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        if (sql.Contains("$organization", StringComparison.Ordinal))
        {
            command.Parameters.AddWithValue("$organization", WorkspaceCatalogScope.OrganizationId.ToString("D"));
        }
        if (workspaceId is { } id && sql.Contains("$workspace", StringComparison.Ordinal))
        {
            command.Parameters.AddWithValue("$workspace", id.ToString("D"));
        }
        return command;
    }

    private static void RequireOne(SqliteCommand command)
    {
        if (command.ExecuteNonQuery() != 1)
        {
            throw Conflict("The workspace deletion operation changed. Refresh its status.");
        }
    }

    private static string? OptionalText(SqliteDataReader reader, int column) => reader.IsDBNull(column) ? null : reader.GetString(column);

    private static WorkspaceDeletionException Conflict(string message) => new(WorkspaceDeletionFailure.Conflict, message);
}
