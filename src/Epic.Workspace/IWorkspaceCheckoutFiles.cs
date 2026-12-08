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

    /// <summary>
    /// Checks that a main checkout and its Git metadata live in the managed repositories directory.
    /// </summary>
    bool IsManagedCheckout(WorkspaceLayout layout, string path);

    /// <summary>
    /// Checks whether an extra worktree is a safe direct child of this checkout's managed worktrees directory.
    /// </summary>
    bool IsManagedWorktree(WorkspaceLayout layout, string checkoutName, string path);

    /// <summary>
    /// Moves a clone and its managed worktree directory aside together or restores any completed move on failure.
    /// </summary>
    ICheckoutQuarantine Quarantine(WorkspaceLayout layout, string checkoutName);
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
