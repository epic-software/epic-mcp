using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Verifies the local paths that workspace deletion is allowed to stage.
/// </summary>
public interface IWorkspaceDeletionFiles
{
    /// <summary>
    /// Distinguishes an absent checkout from an existing path or unresolved worktree data.
    /// </summary>
    bool HasCheckoutEntry(WorkspaceLayout layout, string checkoutName);

    /// <summary>
    /// Proves that an unresolved Git registration has no entry at its original path.
    /// </summary>
    bool IsAbsent(string path);

    /// <summary>
    /// Retains the complete manifest before staging and verifies every path immediately before its move.
    /// </summary>
    Task<ICheckoutQuarantine?> StageAsync(WorkspaceLayout layout, string checkoutName, IReadOnlyList<string> worktrees,
        Func<CheckoutDirectoryMove[], Task<bool>> retainAndRecheck, IReadOnlyDictionary<string, string> inspected,
        Func<CheckoutDirectoryMove, Task> beforeMove);
}
