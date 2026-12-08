using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Reads, chooses, replaces and clears the folder that holds a workspace's managed repositories and worktrees.
/// </summary>
/// <remarks>
/// A save judges the text first, then the folders of the other workspaces, then creates what is missing
/// on disk, and stores last, so a refused save stores nothing. Epic never moves a folder: after a user
/// moved it by hand, saving the new place makes every managed checkout resolve there, because no
/// absolute path of a managed checkout is stored. Instances hold no mutable state and are safe for
/// concurrent calls.
/// </remarks>
/// <param name="storage">Retains the folder and reads what the overlap and clearing rules need.</param>
/// <param name="files">Creates and inspects the folders on the Epic host.</param>
public sealed class WorkspaceFolders(IWorkspaceFolderStorage storage, IWorkspaceFolderFiles files)
{
    private const string NotAFolder =
        "Enter the full path of a local folder below a drive or filesystem root, of at most 150 characters. Network and device paths are not supported.";

    /// <summary>
    /// Reads the folder of one workspace and whether its layout is on disk.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="cancellationToken">Cancels the storage read.</param>
    /// <returns>The folder and its state, or null when the workspace is unknown or outside the host's workspace limit.</returns>
    /// <exception cref="WorkspaceStorageException">The retained workspace cannot be read.</exception>
    public WorkspaceFolderStatus? Read(Guid workspaceId, CancellationToken cancellationToken) =>
        storage.Find(workspaceId, cancellationToken) is { } stored ? Describe(stored.Folder) : null;

    /// <summary>
    /// Chooses or replaces the folder of one workspace, or clears it when the text is blank.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="folder">The typed folder. Null or blank clears the folder. Surrounding white space is ignored.</param>
    /// <param name="cancellationToken">Cancels the storage reads and the save.</param>
    /// <returns>The stored folder, normalized, and its state.</returns>
    /// <exception cref="WorkspaceSetupException">
    /// The workspace is unknown or outside the host's workspace limit; the text is not a workspace folder; the
    /// folder is the same as, inside or around the folder of another workspace; the folder cannot be created;
    /// the folder is cleared while a managed checkout exists; or the workspace changed while it was saved.
    /// Nothing is stored in any of these cases.
    /// </exception>
    /// <exception cref="WorkspaceStorageException">The retained workspace cannot be read or written.</exception>
    /// <remarks>
    /// The refusal for an overlap never names the other workspace, because the caller may not be allowed
    /// to see it. Creating the layout is repeatable: saving the folder a workspace already has creates
    /// what is missing and changes nothing else.
    /// </remarks>
    public WorkspaceFolderStatus Save(Guid workspaceId, string? folder, CancellationToken cancellationToken)
    {
        StoredWorkspaceFolder stored = storage.Find(workspaceId, cancellationToken)
            ?? throw new WorkspaceSetupException("This workspace is not available on this Epic host.");
        WorkspaceLayout? layout = null;
        if (string.IsNullOrWhiteSpace(folder))
        {
            if (stored.HasManagedCheckout)
            {
                throw new WorkspaceSetupException(
                    "This workspace has repositories in its folder. Delete them, or save the folder's new place, before you clear the folder.");
            }
        }
        else
        {
            layout = WorkspaceLayout.TryCreate(folder.Trim()) ?? throw new WorkspaceSetupException(NotAFolder);
        }

        if (!storage.Save(workspaceId, layout, cancellationToken))
        {
            throw new WorkspaceSetupException(layout is null
                ? "The workspace changed while its folder was cleared. Check its managed checkouts and try again."
                : "This folder overlaps the folder of another workspace or the workspace has changed. Check the folder and try again.");
        }

        return Describe(layout?.Folder);
    }

    // A stored folder is judged again, so a value that no longer passes the rule is not handed on.
    private WorkspaceFolderStatus Describe(string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored))
        {
            return new(null, WorkspaceFolderState.None);
        }

        return WorkspaceLayout.TryCreate(stored) is { } layout
            ? new(layout.Folder, files.HasLayout(layout) ? WorkspaceFolderState.Ready : WorkspaceFolderState.Missing)
            : new(null, WorkspaceFolderState.Invalid);
    }
}

/// <summary>
/// States the folder of a workspace and what Epic found for it.
/// </summary>
/// <param name="Folder">The normalized folder, or null when none is chosen or the stored value fails the folder rule.</param>
/// <param name="State">What Epic found for the folder.</param>
public sealed record WorkspaceFolderStatus(string? Folder, WorkspaceFolderState State);

/// <summary>
/// Names what Epic found for the folder of a workspace.
/// </summary>
public enum WorkspaceFolderState
{
    /// <summary>No folder is chosen. Every checkout of the workspace has a path of its own.</summary>
    None,

    /// <summary>The folder and its <c>repos</c> and <c>worktrees</c> folders exist.</summary>
    Ready,

    /// <summary>A folder is stored, but it or its layout is not on disk. The user moved or removed it.</summary>
    Missing,

    /// <summary>The stored value fails the folder rule, so no managed path is published for it.</summary>
    Invalid
}

/// <summary>
/// Holds the stored facts of one workspace that the folder rules read.
/// </summary>
/// <param name="Folder">The folder exactly as storage holds it, or null when none is chosen. It is not judged.</param>
/// <param name="HasManagedCheckout">True when a checkout of the workspace has no path of its own, so its path derives from the folder.</param>
public sealed record StoredWorkspaceFolder(string? Folder, bool HasManagedCheckout);

/// <summary>
/// Retains the folder of a workspace and reads what the overlap and clearing rules need.
/// </summary>
/// <remarks>
/// An implementation applies the host's workspace limit itself, because these operations are not keyed
/// through a catalog call.
/// </remarks>
public interface IWorkspaceFolderStorage
{
    /// <summary>
    /// Reads the folder of one workspace and whether a checkout depends on it.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The stored facts, or null when the workspace is unknown or outside the host's workspace limit.</returns>
    StoredWorkspaceFolder? Find(Guid workspaceId, CancellationToken cancellationToken);

    /// <summary>
    /// Reads the folders of every other workspace in the database, for the overlap rule.
    /// </summary>
    /// <param name="workspaceId">The workspace whose folder is being chosen.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>
    /// The stored folders, not judged, also of workspaces the host may not see: they share the same disk.
    /// Empty when the given workspace is outside the host's workspace limit.
    /// </returns>
    string[] OtherFolders(Guid workspaceId, CancellationToken cancellationToken);

    /// <summary>
    /// Stores or clears the folder when the facts the caller judged still hold.
    /// </summary>
    /// <param name="workspaceId">The workspace.</param>
    /// <param name="layout">The admitted folder, or null to clear it.</param>
    /// <param name="cancellationToken">Cancels the write.</param>
    /// <returns>
    /// True when the folder is stored. False, with nothing stored, when the workspace is unknown or outside
    /// the host's workspace limit, when the folder overlaps the folder another workspace has by now, or
    /// when a folder is cleared while a managed checkout exists.
    /// </returns>
    /// <remarks>The rules are judged again in the same write, so two concurrent saves cannot both pass.</remarks>
    bool Save(Guid workspaceId, WorkspaceLayout? layout, CancellationToken cancellationToken);
}

/// <summary>
/// Creates and inspects the folders of a workspace layout on the Epic host.
/// </summary>
public interface IWorkspaceFolderFiles
{
    /// <summary>
    /// Tells whether the layout is on disk, without changing anything.
    /// </summary>
    /// <param name="layout">The layout of an admitted folder.</param>
    /// <returns>True when the <c>repos</c> and <c>worktrees</c> folders both exist.</returns>
    bool HasLayout(WorkspaceLayout layout);

    /// <summary>
    /// Creates the workspace folder when only its last segment is missing, and <c>repos</c> and <c>worktrees</c> in it.
    /// </summary>
    /// <param name="layout">The layout of an admitted folder.</param>
    /// <exception cref="WorkspaceSetupException">The parent of a missing folder does not exist, or the host refuses to create a folder.</exception>
    /// <remarks>Existing folders and their content are left as they are, so the call is repeatable.</remarks>
    /// <param name="reservedFolders">The folder paths held by other workspaces during the serialized write.</param>
    /// <param name="cancellationToken">Stops filesystem inspection before the write commits.</param>
    /// <returns>False when the layout overlaps another workspace's folder.</returns>
    bool TryEnsureLayout(WorkspaceLayout layout, IReadOnlyList<string> reservedFolders, CancellationToken cancellationToken);
}
