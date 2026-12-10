namespace Epic.Workspace;

/// <summary>
/// Retains the database state and recovery manifest of one workspace deletion.
/// </summary>
public interface IWorkspaceDeletionStore
{
    /// <summary>
    /// Serializes filesystem recovery and deletion across processes using the same catalog.
    /// </summary>
    IDisposable Acquire();

    /// <summary>
    /// Reads the scoped workspace and fingerprints the records a confirmed purge would remove.
    /// </summary>
    WorkspaceDeletionSnapshot? Snapshot(Guid workspaceId, CancellationToken cancellationToken);

    /// <summary>
    /// Reads recovery operations the current host can access.
    /// </summary>
    WorkspaceDeletionJournal[] Pending();

    /// <summary>
    /// Rechecks the approved data snapshot under the writer lock and admits one operation.
    /// </summary>
    void Begin(WorkspaceDeletionSnapshot snapshot, WorkspaceDeletionJournal journal, CancellationToken cancellationToken);

    /// <summary>
    /// Persists a checkout's complete move list before any of its paths are moved.
    /// </summary>
    void RetainMoves(WorkspaceDeletionJournal journal);

    /// <summary>
    /// Removes workspace-owned records and commits the recovery phase in the same transaction.
    /// </summary>
    void Purge(WorkspaceDeletionJournal journal, CancellationToken cancellationToken);

    /// <summary>
    /// Releases the exclusion marker after verified recovery.
    /// </summary>
    void Forget(WorkspaceDeletionJournal journal);
}

/// <summary>
/// Identifies the database rows and managed checkout names observed during a deletion preview.
/// </summary>
public sealed record WorkspaceDeletionSnapshot(Guid WorkspaceId, string Name, string? Folder, string[] CheckoutNames,
    IReadOnlyDictionary<string, long> Counts, string Fingerprint, string? Blocker);

/// <summary>
/// Retains the staged checkout identities independently of the workspace row.
/// </summary>
public sealed record WorkspaceDeletionJournal(Guid WorkspaceId, Guid OperationId, string? Folder, string? LayoutIdentity,
    bool RequiresCheckout, bool Committed, CheckoutDeletionIntent[] Moves);
