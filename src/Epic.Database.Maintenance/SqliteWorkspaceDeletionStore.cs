using System.Text.Json;
using Epic.Designer.Data.Sql;
using Epic.Index.Data.Sql;
using Epic.Infra.Sqlite;
using Epic.Reviews.Data.Sql;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;
using Microsoft.Data.Sqlite;

namespace Epic.Database.Maintenance;

/// <summary>
/// Uses a shared SQLite writer for the complete purge, including data owned by disabled module surfaces.
/// </summary>
internal sealed class SqliteWorkspaceDeletionStore(string databasePath, WorkspaceAccess access, TimeProvider clock, IWorkspaceActivity activity)
    : IWorkspaceDeletionStore
{
    private const int Restored = 3;
    private const int Complete = 4;
    private static readonly TimeSpan s_terminalRetention = TimeSpan.FromMinutes(30);
    private static readonly IReadOnlyList<WorkspaceOwnedTable> s_tables =
        [.. ReviewsWorkspaceRows.Tables, .. IndexDataModel.WorkspaceOwnedTables, .. DesignerWorkspaceRows.Tables, .. WorkspaceCatalogRows.Tables];

    /// <inheritdoc />
    public IDisposable Acquire(Guid workspaceId)
    {
        DemandScope(workspaceId);
        try
        {
            return activity.Acquire(workspaceId, exclusive: true);
        }
        catch (WorkspaceActivityBusyException)
        {
            throw new WorkspaceDeletionException(WorkspaceDeletionFailure.Busy,
                "Checkout or review publication work is still in progress. Try again when it finishes.");
        }
    }

    /// <inheritdoc />
    public WorkspaceDeletionSnapshot? Snapshot(Guid workspaceId, bool includeImpact, CancellationToken cancellationToken) =>
        access.Allows(workspaceId) ? Execute(false, transaction => ReadSnapshot(transaction, workspaceId, includeImpact, cancellationToken)) : null;

    /// <inheritdoc />
    public WorkspaceDeletionJournal[] Pending() => Execute(false, transaction =>
    {
        using SqliteCommand command = Command(transaction, """
            SELECT WorkspaceId, OperationId, Folder, LayoutIdentity, RequiresCheckout, Phase, Moves
            FROM WorkspaceDeletionOperations WHERE OrganizationId = $organization AND Phase IN (0, 1) ORDER BY WorkspaceId;
            """);
        using SqliteDataReader reader = command.ExecuteReader();
        var journals = new List<WorkspaceDeletionJournal>();
        while (reader.Read())
        {
            if (access.Allows(reader.GetGuid(0)))
            {
                journals.Add(ReadJournal(reader));
            }
        }
        return journals.ToArray();
    });

    /// <inheritdoc />
    public WorkspaceDeletionJournal? Find(Guid workspaceId, Guid operationId)
    {
        DemandScope(workspaceId);
        return Execute(false, transaction =>
        {
            using SqliteCommand command = Command(transaction, """
                SELECT WorkspaceId, OperationId, Folder, LayoutIdentity, RequiresCheckout, Phase, Moves
                FROM WorkspaceDeletionOperations
                WHERE WorkspaceId = $workspace AND OrganizationId = $organization AND OperationId = $operation
                    AND (SettledUtcTicks IS NULL OR SettledUtcTicks >= $cutoff);
                """, workspaceId);
            command.Parameters.AddWithValue("$operation", operationId.ToString("D"));
            command.Parameters.AddWithValue("$cutoff", Cutoff());
            using SqliteDataReader reader = command.ExecuteReader();
            return reader.Read() ? ReadJournal(reader) : null;
        });
    }

    /// <inheritdoc />
    public void Begin(WorkspaceDeletionSnapshot snapshot, WorkspaceDeletionJournal journal, DateTimeOffset? approvalExpires,
        CancellationToken cancellationToken) =>
        Execute(true, transaction =>
        {
            DemandScope(journal.WorkspaceId);
            if (approvalExpires <= clock.GetUtcNow())
            {
                throw new WorkspaceDeletionException(WorkspaceDeletionFailure.StaleApproval, "The deletion preview expired. Preview the workspace again.");
            }
            WorkspaceDeletionSnapshot? current = ReadSnapshot(transaction, journal.WorkspaceId, includeImpact: false, cancellationToken);
            if (current?.Blocker is { } blocker)
            {
                throw Conflict(blocker);
            }
            if (current is null || current.Revision != snapshot.Revision || current.WorkspaceId != snapshot.WorkspaceId)
            {
                throw Stale();
            }

            cancellationToken.ThrowIfCancellationRequested();
            PruneSettled(transaction);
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

    /// <inheritdoc />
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

    /// <inheritdoc />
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

        DeleteRows(transaction, ReviewsWorkspaceRows.Tables, journal.WorkspaceId, cancellationToken);
        DeleteRows(transaction, IndexDataModel.WorkspaceOwnedTables, journal.WorkspaceId, cancellationToken);
        DeleteRows(transaction, DesignerWorkspaceRows.Tables, journal.WorkspaceId, cancellationToken);
        DeleteRows(transaction, WorkspaceCatalogRows.Tables, journal.WorkspaceId, cancellationToken);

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

    /// <inheritdoc />
    public void Settle(WorkspaceDeletionJournal journal) => Execute(true, transaction =>
    {
        using SqliteCommand command = JournalCommand(transaction, journal, """
            UPDATE WorkspaceDeletionOperations
            SET Phase = $settled, Folder = NULL, LayoutIdentity = NULL, Moves = '[]', SettledUtcTicks = $now
            WHERE WorkspaceId = $workspace AND OrganizationId = $organization AND OperationId = $operation AND Phase = $phase;
            """);
        command.Parameters.AddWithValue("$phase", journal.Committed ? WorkspaceDeletionSchema.Committed : WorkspaceDeletionSchema.Staging);
        command.Parameters.AddWithValue("$settled", journal.Committed ? Complete : Restored);
        command.Parameters.AddWithValue("$now", clock.GetUtcNow().UtcTicks);
        RequireOne(command);
        if (!journal.Committed)
        {
            using SqliteCommand advance = Command(transaction, """
                UPDATE Workspaces SET DeletionRevision = DeletionRevision + 1
                WHERE WorkspaceId = $workspace AND OrganizationId = $organization;
                """, journal.WorkspaceId);
            RequireOne(advance);
        }
        return true;
    });

    /// <inheritdoc />
    public void PruneSettled()
    {
        bool expired = Execute(false, transaction =>
        {
            using SqliteCommand command = Command(transaction, """
                SELECT EXISTS (
                    SELECT 1 FROM WorkspaceDeletionOperations WHERE OrganizationId = $organization AND SettledUtcTicks < $cutoff
                );
                """);
            command.Parameters.AddWithValue("$cutoff", Cutoff());
            return command.ExecuteScalar() is 1L;
        });
        if (expired)
        {
            Execute(true, transaction =>
            {
                PruneSettled(transaction);
                return true;
            });
        }
    }

    private WorkspaceDeletionSnapshot? ReadSnapshot(SqliteTransaction transaction, Guid workspaceId,
        bool includeImpact, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string name;
        string? folder;
        long revision;
        using (SqliteCommand command = Command(transaction, """
            SELECT Name, Folder, DeletionRevision FROM Workspaces WHERE WorkspaceId = $workspace AND OrganizationId = $organization;
            """, workspaceId))
        using (SqliteDataReader reader = command.ExecuteReader())
        {
            if (!reader.Read())
            {
                return null;
            }

            name = reader.GetString(0);
            folder = OptionalText(reader, 1);
            revision = reader.GetInt64(2);
        }

        string? blocker = Blocker(transaction, workspaceId);
        IReadOnlyDictionary<string, long> counts = includeImpact ? CountRows(transaction, workspaceId, cancellationToken)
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

        return new(workspaceId, name, folder, checkoutNames.ToArray(), counts, revision, blocker,
            includeImpact && HasUncertainPublications(transaction, workspaceId));
    }

    private string? Blocker(SqliteTransaction transaction, Guid workspaceId)
    {
        using SqliteCommand command = Command(transaction, """
            SELECT CASE
                WHEN EXISTS (SELECT 1 FROM WorkspaceDeletionOperations WHERE WorkspaceId = $workspace AND Phase IN (0, 1, 2))
                    THEN 'A deletion already holds this workspace.'
                WHEN EXISTS (SELECT 1 FROM WorkspaceCheckoutDeletions WHERE WorkspaceId = $workspace)
                  OR EXISTS (SELECT 1 FROM WorkspaceCheckoutLinks WHERE WorkspaceId = $workspace)
                    THEN 'Finish checkout recovery before deleting the workspace.'
                WHEN EXISTS (SELECT 1 FROM WorkspaceCheckoutOperations WHERE WorkspaceId = $workspace
                             AND ((Failure IS NULL AND HeartbeatUtc >= $cutoff) OR (Folder IS NOT NULL AND Kind IN ('Link', 'Clone'))))
                    THEN 'Finish or recover checkout operations before deleting the workspace.'
            END;
            """, workspaceId);
        command.Parameters.AddWithValue("$cutoff", (clock.GetUtcNow() - CheckoutOperation.Lease).UtcTicks);
        return command.ExecuteScalar() as string;
    }

    private static bool HasUncertainPublications(SqliteTransaction transaction, Guid workspaceId)
    {
        using SqliteCommand command = Command(transaction, """
            SELECT EXISTS (
                SELECT 1 FROM FindingCommentPublications p JOIN Findings f USING (FindingId)
                JOIN Repositories r USING (RepositoryId) WHERE r.OwnerWorkspaceId = $workspace AND p.Status = 'Uncertain'
                UNION ALL
                SELECT 1 FROM FindingIssuePublications p JOIN Findings f USING (FindingId)
                JOIN Repositories r USING (RepositoryId) WHERE r.OwnerWorkspaceId = $workspace AND p.Status = 'Uncertain'
            );
            """, workspaceId);
        return command.ExecuteScalar() is 1L;
    }

    private static Dictionary<string, long> CountRows(SqliteTransaction transaction, Guid workspaceId, CancellationToken cancellationToken)
    {
        var counts = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (WorkspaceOwnedTable table in s_tables)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using SqliteCommand command = Command(transaction,
                $"""SELECT count(*) FROM "{table.Name}" AS owned WHERE {table.Owner("owned")} = $workspace;""", workspaceId);
            if (command.ExecuteScalar() is long count && count != 0)
            {
                counts.Add(table.Name, count);
            }
        }
        return counts;
    }

    private static void DeleteRows(SqliteTransaction transaction, IReadOnlyList<WorkspaceOwnedTable> tables, Guid workspaceId,
        CancellationToken cancellationToken)
    {
        foreach (WorkspaceOwnedTable table in tables)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (table.Name == "DesignerProcessFlows")
            {
                DeleteFlowTree(transaction, workspaceId, cancellationToken);
                continue;
            }

            using SqliteCommand command = Command(transaction,
                $"""DELETE FROM "{table.Name}" AS owned WHERE {table.Owner("owned")} = $workspace;""", workspaceId);
            int deleted = command.ExecuteNonQuery();
            if (table.Name == "Workspaces" && deleted != 1)
            {
                throw Conflict("The workspace record changed before its deletion could commit.");
            }
        }
    }

    private static void DeleteFlowTree(SqliteTransaction transaction, Guid workspaceId, CancellationToken cancellationToken)
    {
        using SqliteCommand delete = Command(transaction, """
            DELETE FROM DesignerProcessFlows AS parent
            WHERE parent.WorkspaceId = $workspace AND NOT EXISTS (
                SELECT 1 FROM DesignerProcessFlows child WHERE child.WorkspaceId = parent.WorkspaceId
                AND child.DomainId = parent.DomainId AND child.ParentFlowId = parent.Id
            );
            """, workspaceId);
        do
        {
            cancellationToken.ThrowIfCancellationRequested();
        } while (delete.ExecuteNonQuery() != 0);

        using SqliteCommand remaining = Command(transaction,
            "SELECT EXISTS (SELECT 1 FROM DesignerProcessFlows WHERE WorkspaceId = $workspace);", workspaceId);
        if (remaining.ExecuteScalar() is 1L)
        {
            throw Conflict("The Designer flow hierarchy contains a cycle. Resolve it before deleting the workspace.");
        }
    }

    private long Cutoff() => (clock.GetUtcNow() - s_terminalRetention).UtcTicks;

    private void PruneSettled(SqliteTransaction transaction)
    {
        using SqliteCommand command = Command(transaction,
            "DELETE FROM WorkspaceDeletionOperations WHERE OrganizationId = $organization AND SettledUtcTicks < $cutoff;");
        command.Parameters.AddWithValue("$cutoff", Cutoff());
        command.ExecuteNonQuery();
    }

    private static WorkspaceDeletionJournal ReadJournal(SqliteDataReader reader)
    {
        int phase = reader.GetInt32(5);
        return new(reader.GetGuid(0), reader.GetGuid(1), OptionalText(reader, 2), OptionalText(reader, 3), reader.GetBoolean(4),
            phase is WorkspaceDeletionSchema.Committed or Complete,
            JsonSerializer.Deserialize<CheckoutDeletionIntent[]>(reader.GetString(6)) ?? throw new JsonException(),
            phase is Restored or Complete);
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

    private static WorkspaceDeletionException Stale() =>
        new(WorkspaceDeletionFailure.StaleApproval, "The workspace data changed after the preview.");

    private static WorkspaceDeletionException Conflict(string message) => new(WorkspaceDeletionFailure.Conflict, message);
}
