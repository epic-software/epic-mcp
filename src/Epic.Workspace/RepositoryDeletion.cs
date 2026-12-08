using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Releases a workspace assignment while preserving the repository's identity and history.
/// </summary>
public sealed class RepositoryDeletion(IWorkspaceCheckoutStore store, IWorkspaceCheckoutFiles files, IRepositoryWorktreeReader reader,
    CheckoutOperations operations)
{
    /// <summary>
    /// Checks local-only work before quarantining managed directories and releasing the assignment.
    /// </summary>
    /// <param name="command">The assignment to release, what the user confirmed and what the caller may remove.</param>
    /// <param name="cancellationToken">Cancels reads and the catalog operation before commit.</param>
    /// <returns>
    /// What the deletion did or needs confirmed, or <see cref="RepositoryDeletionOutcome.CheckoutPermissionRequired"/>
    /// when managed checkout data is on disk and the command does not allow removing it. In that case nothing was
    /// read from Git, moved or released.
    /// </returns>
    /// <exception cref="WorkspaceSetupException">The workspace is not available, or the repository is not registered in it.</exception>
    /// <exception cref="WorkspaceWorktreeException">The assignment changed while the deletion ran, or another checkout operation holds it.</exception>
    public Task<RepositoryDeletionOutcome> DeleteAsync(DeleteRepository command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        string firstName = Assignment(Load(command.WorkspaceId, cancellationToken), command.RepositoryId).CheckoutName;
        return operations.RunAsync(command.WorkspaceId, firstName, async token =>
        {
            WorkspaceCheckouts current = Load(command.WorkspaceId, token);
            WorkspaceRepository assignment = Assignment(current, command.RepositoryId);
            if (!RepositorySelection.NameEquals(firstName, assignment.CheckoutName))
            {
                throw Changed();
            }

            WorkspaceLayout? layout = current.Workspace.Layout;
            if (!assignment.Placement.IsManaged || layout is null || current.Workspace.CheckoutPath(assignment.RepositoryId) is not { } path
                || !files.IsManagedCheckout(layout, path))
            {
                return TryRelease(current, assignment, token) ? RepositoryDeletionOutcome.From(new(true, [], [])) : throw Changed();
            }

            if (!command.CanRemoveCheckout)
            {
                return RepositoryDeletionOutcome.CheckoutPermissionRequired;
            }

            RepositoryWorktreeLocation[] worktrees = await reader.LocationsAsync(path, token);
            string[] outside = [.. worktrees.Where(tree => !RepositorySelection.NameEquals(tree.Path, path)
                && !files.IsManagedWorktree(layout, assignment.CheckoutName, tree.Path))
                .Select(tree => tree.Branch ?? Path.GetFileName(tree.Path))];
            if (!command.DiscardWork)
            {
                string[] local = await reader.LocalOnlyWorkAsync(path, token);
                if (local.Length > 0 || outside.Length > 0)
                {
                    return RepositoryDeletionOutcome.From(new(false, local, outside));
                }
            }

            token.ThrowIfCancellationRequested();
            ICheckoutQuarantine quarantine = files.Quarantine(layout, assignment.CheckoutName);
            Release(current, assignment, quarantine, token);
            try
            {
                quarantine.Remove();
                return RepositoryDeletionOutcome.From(new(true, [], outside));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return RepositoryDeletionOutcome.From(new(true, [], outside,
                    "The repository was released. A moved checkout folder could not be removed."));
            }
        }, cancellationToken);
    }

    private WorkspaceCheckouts Load(Guid workspaceId, CancellationToken cancellationToken) =>
        store.Read(checkouts => RepositorySelection.Require(checkouts, workspaceId), cancellationToken);

    private static WorkspaceRepository Assignment(WorkspaceCheckouts checkouts, Guid repositoryId) =>
        RepositorySelection.Repository(checkouts, repositoryId).Assignment!;

    private void Release(WorkspaceCheckouts seen, WorkspaceRepository assignment, ICheckoutQuarantine quarantine,
        CancellationToken cancellationToken)
    {
        try
        {
            if (TryRelease(seen, assignment, cancellationToken))
            {
                return;
            }
        }
        catch (WorkspaceStorageException error) when (error.OutcomeUnknown)
        {
            // When the commit outcome cannot be read, the quarantined data must stay available for recovery.
            WorkspaceCheckouts? now = store.Read(checkouts => checkouts.Find(seen.Workspace.Id), CancellationToken.None);
            if (now is not null && now.Workspace.FindAssignment(assignment.RepositoryId) is null)
            {
                return;
            }

            if (now?.Workspace.FindAssignment(assignment.RepositoryId) is not null)
            {
                quarantine.Restore();
            }

            throw;
        }
        catch
        {
            quarantine.Restore();
            throw;
        }

        quarantine.Restore();
        throw Changed();
    }

    /// <summary>
    /// Releases the assignment only while the folder and the assignment are still as the caller saw them.
    /// </summary>
    /// <param name="seen">The workspace as the caller read it before it looked at the disk.</param>
    /// <param name="assignment">The assignment of that read that the caller acted on.</param>
    /// <param name="cancellationToken">Cancels the storage operation before commit.</param>
    /// <returns>True when the release was stored; false when the workspace, its folder or the assignment changed.</returns>
    private bool TryRelease(WorkspaceCheckouts seen, WorkspaceRepository assignment, CancellationToken cancellationToken) =>
        store.Write(checkouts =>
        {
            if (RepositorySelection.Unchanged(checkouts, seen, assignment) is not { } held
                || !held.Workspace.UnassignRepository(held.Repository))
            {
                return false;
            }

            // The repository and its remotes stay, because reviews and designs refer to them after the release.
            checkouts.RemoveAssignment(held.Assignment);
            return true;
        }, cancellationToken);

    private static WorkspaceWorktreeException Changed() => new("The repository changed. Refresh the repository list and try again.");
}

/// <summary>
/// Asks to release one repository from a workspace and to remove the checkout data Epic manages for it.
/// </summary>
/// <param name="WorkspaceId">The workspace whose assignment should be released.</param>
/// <param name="RepositoryId">The assigned repository.</param>
/// <param name="DiscardWork">Whether the user confirmed the loss of local-only work.</param>
/// <param name="CanRemoveCheckout">
/// Whether the caller was granted the checkout operation that reading and removing managed checkout data is. A release that
/// finds no managed checkout on disk does not need it, so a caller asks without it first and grants it only when the
/// deletion answers <see cref="RepositoryDeletionOutcome.CheckoutPermissionRequired"/>.
/// </param>
public sealed record DeleteRepository(Guid WorkspaceId, Guid RepositoryId, bool DiscardWork, bool CanRemoveCheckout);

/// <summary>
/// Tells whether a deletion ran, or stopped because removing managed checkout data needs a permission the command did not carry.
/// </summary>
public sealed class RepositoryDeletionOutcome
{
    private RepositoryDeletionOutcome(RepositoryDeletionResult? result) => Result = result;

    /// <summary>
    /// The deletion found managed checkout data on disk and stopped before it read Git, moved a folder or released the assignment.
    /// </summary>
    public static RepositoryDeletionOutcome CheckoutPermissionRequired { get; } = new(null);

    /// <summary>
    /// What the deletion did or needs confirmed, or null when it stopped for <see cref="CheckoutPermissionRequired"/>.
    /// </summary>
    public RepositoryDeletionResult? Result { get; }

    /// <summary>
    /// Wraps the result of a deletion that was allowed to run.
    /// </summary>
    /// <param name="result">The released repository, or the local work that still needs confirmation.</param>
    /// <returns>An outcome that carries the result.</returns>
    public static RepositoryDeletionOutcome From(RepositoryDeletionResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return new(result);
    }
}

/// <summary>
/// Reports a released repository or the local work that still needs confirmation.
/// </summary>
/// <param name="Deleted">Whether the repository assignment was released.</param>
/// <param name="LocalWork">Local-only changes, commits or stashes that need approval.</param>
/// <param name="OutsideWorktrees">Names of outside worktrees left in place.</param>
/// <param name="CleanupError">Reason a moved directory could not be removed after the catalog committed.</param>
public sealed record RepositoryDeletionResult(bool Deleted, string[] LocalWork, string[] OutsideWorktrees, string? CleanupError = null);
