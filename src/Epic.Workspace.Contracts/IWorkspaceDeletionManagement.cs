namespace Epic.Workspace.Contracts;

/// <summary>
/// Exposes workspace deletion to the authenticated management surface.
/// </summary>
public interface IWorkspaceDeletionManagement
{
    /// <summary>
    /// Lists unresolved operations in the caller's scope.
    /// </summary>
    WorkspaceDeletionStatus[] Pending(bool canCheckout);

    /// <summary>
    /// Reads the retained state of the selected operation.
    /// </summary>
    WorkspaceDeletionStatus Status(Guid workspaceId, Guid operationId, bool canCheckout);

    /// <summary>
    /// Reports the scope and issues a receipt for a confirmable plan.
    /// </summary>
    Task<WorkspaceDeletionPreview> PreviewAsync(Guid workspaceId, bool canCheckout, CancellationToken cancellationToken);

    /// <summary>
    /// Applies a confirmed plan or resumes the retained operation.
    /// </summary>
    Task<WorkspaceDeletionStatus> DeleteAsync(Guid workspaceId, Guid operationId, bool retry, bool canCheckout, CancellationToken cancellationToken);
}

/// <summary>
/// Provides the user-visible scope of an approval without exposing filesystem recovery identities.
/// </summary>
public sealed record WorkspaceDeletionPreview(string Name, IReadOnlyDictionary<string, long> Counts, string[] ManagedPaths,
    string[] LocalWork, string? Blocker, Guid? Receipt, bool HasUncertainPublications = false);

/// <summary>
/// Tells the UI whether to remove a workspace from the list or offer recovery.
/// </summary>
public sealed record WorkspaceDeletionStatus(Guid WorkspaceId, Guid OperationId, bool Committed, bool CleanupPending = false,
    string? CleanupError = null, bool RecoveryPending = false);

/// <summary>
/// Describes a refused deletion so the UI can respond without parsing its message.
/// </summary>
public enum WorkspaceDeletionFailure
{
    /// <summary>
    /// The workspace is missing or outside the host scope.
    /// </summary>
    Unavailable,
    /// <summary>
    /// The caller cannot approve filesystem deletion.
    /// </summary>
    CheckoutForbidden,
    /// <summary>
    /// The approved plan cannot be applied to the retained state.
    /// </summary>
    Conflict,
    /// <summary>
    /// Authorizing the deletion requires a fresh preview.
    /// </summary>
    StaleApproval,
    /// <summary>
    /// A checkout, publication, or recovery still holds the workspace.
    /// </summary>
    Busy,
    /// <summary>
    /// The precommit recovery settled and the deletion did not commit.
    /// </summary>
    Restored
}

/// <summary>
/// Reports a stable refusal with a user-facing explanation.
/// </summary>
public sealed class WorkspaceDeletionException(WorkspaceDeletionFailure failure, string message, Exception? cause = null) : Exception(message, cause)
{
    /// <summary>
    /// The boundary that refused the operation.
    /// </summary>
    public WorkspaceDeletionFailure Failure { get; } = failure;
}
