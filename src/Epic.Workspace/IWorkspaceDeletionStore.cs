namespace Epic.Workspace;

/// <summary>
/// Retains the database state and recovery manifest of one workspace deletion.
/// </summary>
public interface IWorkspaceDeletionStore
{
    /// <summary>
    /// Serializes filesystem recovery and deletion across processes using the same catalog.
    /// </summary>
    IDisposable Acquire(Guid workspaceId);

    /// <summary>
    /// Identifies a checkout path that contains installation storage required for recovery.
    /// </summary>
    bool ProtectsPath(string path);

    /// <summary>
    /// Reads the scoped workspace and the revision that a confirmation must still match.
    /// </summary>
    WorkspaceDeletionSnapshot? Snapshot(Guid workspaceId, bool includeImpact, CancellationToken cancellationToken);

    /// <summary>
    /// Reads recovery operations the current host can access.
    /// </summary>
    WorkspaceDeletionJournal[] Pending();

    /// <summary>
    /// Resolves an admitted operation even after the workspace has been removed.
    /// </summary>
    WorkspaceDeletionJournal? Find(Guid workspaceId, Guid operationId);

    /// <summary>
    /// Rechecks the approved data snapshot under the writer lock and admits one operation.
    /// </summary>
    void Begin(WorkspaceDeletionSnapshot snapshot, WorkspaceDeletionJournal journal, DateTimeOffset? approvalExpires, CancellationToken cancellationToken);

    /// <summary>
    /// Persists a checkout's complete move list before any of its paths are moved.
    /// </summary>
    void RetainMoves(WorkspaceDeletionJournal journal);

    /// <summary>
    /// Removes workspace-owned records and commits the recovery phase in the same transaction.
    /// </summary>
    void Purge(WorkspaceDeletionJournal journal, CancellationToken cancellationToken);

    /// <summary>
    /// Releases the exclusion marker and retains a scrubbed result after verified recovery.
    /// </summary>
    void Settle(WorkspaceDeletionJournal journal);

    /// <summary>
    /// Prunes expired terminal outcomes during host recovery and leaves pending operations in place.
    /// </summary>
    void PruneSettled();
}

/// <summary>
/// Identifies the database rows and managed checkout names observed during a deletion preview.
/// </summary>
public sealed record WorkspaceDeletionSnapshot(Guid WorkspaceId, string Name, string? Folder, string[] CheckoutNames,
    IReadOnlyDictionary<string, long> Counts, long Revision, string? Blocker, bool HasUncertainPublications = false);

/// <summary>
/// Retains the staged checkout identities independently of the workspace row.
/// </summary>
public sealed record WorkspaceDeletionJournal(Guid WorkspaceId, Guid OperationId, string? Folder, string? LayoutIdentity,
    bool RequiresCheckout, bool Committed, CheckoutDeletionIntent[] Moves, bool Settled = false);
