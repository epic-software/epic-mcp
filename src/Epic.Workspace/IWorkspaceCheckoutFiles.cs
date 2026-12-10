using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Inspects and quarantines checkouts on the workspace host.
/// </summary>
public interface IWorkspaceCheckoutFiles
{
    /// <summary>
    /// Lists direct clone directory names in the layout that are eligible for synchronization.
    /// </summary>
    string[] GitFolders(WorkspaceLayout layout);

    /// <summary>
    /// Checks for a Git marker without starting Git.
    /// </summary>
    bool IsCheckout(string path);

    /// <summary>Identifies the existing layout before a checkout operation can reserve it.</summary>
    string LayoutIdentity(WorkspaceLayout layout);

    /// <summary>
    /// Checks that a main checkout and its Git metadata live in the managed repositories directory.
    /// </summary>
    bool IsManagedCheckout(WorkspaceLayout layout, string path);

    /// <summary>
    /// Distinguishes an absent checkout from an existing path or unresolved worktree data.
    /// </summary>
    bool HasCheckoutEntry(WorkspaceLayout layout, string checkoutName);

    /// <summary>
    /// Checks whether an extra worktree is a safe direct child of this checkout's managed worktrees directory.
    /// </summary>
    bool IsManagedWorktree(WorkspaceLayout layout, string checkoutName, string path);

    /// <summary>
    /// Holds the checkout's filesystem mutation gate until the caller disposes it.
    /// </summary>
    IDisposable AcquireMutation(WorkspaceLayout layout, string checkoutName);

    /// <summary>
    /// Locates an interrupted registration removal without changing the checkout.
    /// </summary>
    string? WorktreeRemovalJournalPath(WorkspaceLayout layout, string checkoutName);

    /// <summary>
    /// Restores unapproved worktree registrations whose names are free and finishes approved cleanup under the checkout mutation lock.
    /// </summary>
    void RecoverWorktreeRemoval(WorkspaceLayout layout, string checkoutName);

    /// <summary>
    /// Seals a completed staged clone and records the directory identities before it is published.
    /// </summary>
    CheckoutCloneProof SealClone(WorkspaceLayout layout, Guid operationId);

    /// <summary>
    /// Checks the published destination for the exact sealed checkout without changing it.
    /// </summary>
    CheckoutLinkDestination InspectLink(WorkspaceLayout layout, CheckoutLinkIntent link);

    /// <summary>
    /// Moves a clone and the admitted registered worktrees aside or restores any completed move on failure.
    /// </summary>
    Task<ICheckoutQuarantine?> QuarantineAsync(WorkspaceLayout layout, string checkoutName, IReadOnlyList<string> worktrees,
        Func<CheckoutDirectoryMove[], Task<bool>> retainAndRecheck, IReadOnlyDictionary<string, string>? inspected = null);

    /// <summary>
    /// Reconciles a previously recorded quarantine without moving or deleting a replacement directory.
    /// </summary>
    void RecoverQuarantine(WorkspaceLayout layout, CheckoutDeletionIntent deletion);

    /// <summary>
    /// Removes what an interrupted clone left in the staging folder of its operation.
    /// </summary>
    /// <param name="layout">The workspace folder the clone was staged in.</param>
    /// <param name="operationId">The abandoned checkout operation that owned the clone.</param>
    /// <remarks>
    /// Returns true only when the staging folder is gone. A refusal keeps its operation available for recovery.
    /// </remarks>
    bool RemoveStagedClone(WorkspaceLayout layout, Guid operationId);
}

/// <summary>
/// Holds the directories moved aside while storage decides whether to release a repository assignment.
/// </summary>
public interface ICheckoutQuarantine
{
    /// <summary>
    /// Restores the moved directories after the storage transaction was rejected.
    /// </summary>
    void Restore();

    /// <summary>
    /// Removes the moved directories after the storage transaction committed.
    /// </summary>
    void Remove();
}
