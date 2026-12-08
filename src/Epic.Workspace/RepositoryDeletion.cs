using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Releases a workspace assignment while preserving the repository's identity and history.
/// </summary>
public sealed class RepositoryDeletion(IRepositoryLinkStorage storage, IWorkspaceCheckoutFiles files, IRepositoryWorktreeReader reader,
    CheckoutOperations operations)
{
    /// <summary>
    /// Checks local-only work before quarantining managed directories and releasing the assignment.
    /// </summary>
    /// <param name="workspaceId">Workspace whose assignment should be released.</param>
    /// <param name="repositoryId">The assigned repository.</param>
    /// <param name="discardWork">Whether the caller confirmed loss of local-only work.</param>
    /// <param name="demandCheckout">Checks permission immediately before reading and removing managed checkout data.</param>
    /// <param name="cancellationToken">Cancels reads and the catalog operation before commit.</param>
    public Task<RepositoryDeletionResult> DeleteAsync(Guid workspaceId, Guid repositoryId, bool discardWork, Action demandCheckout,
        CancellationToken cancellationToken)
    {
        ManagedRepositoryCheckout initial = RepositorySelection.Checkout(RepositorySelection.Read(storage, workspaceId, cancellationToken), repositoryId);
        return operations.RunAsync(workspaceId, initial.CheckoutName, async token =>
        {
            RepositoryLinkSnapshot current = RepositorySelection.Read(storage, workspaceId, token);
            ManagedRepositoryCheckout checkout = RepositorySelection.Checkout(current, repositoryId);
            if (!RepositorySelection.NameEquals(initial.CheckoutName, checkout.CheckoutName))
            {
                throw Changed();
            }

            var layout = WorkspaceLayout.TryCreate(current.Folder);
            if (checkout.StoredPath is not null || layout is null || checkout.CheckoutPath is not { } path
                || !files.IsManagedCheckout(layout, path))
            {
                return storage.TryRelease(workspaceId, current.Folder, checkout, token) ? new RepositoryDeletionResult(true, [], []) : throw Changed();
            }

            demandCheckout();
            RepositoryWorktreeLocation[] worktrees = await reader.LocationsAsync(path, token);
            string[] outside = [.. worktrees.Where(tree => !RepositorySelection.NameEquals(tree.Path, path)
                && !files.IsManagedWorktree(layout, checkout.CheckoutName, tree.Path))
                .Select(tree => tree.Branch ?? Path.GetFileName(tree.Path))];
            if (!discardWork)
            {
                string[] local = await reader.LocalOnlyWorkAsync(path, token);
                if (local.Length > 0 || outside.Length > 0)
                {
                    return new(false, local, outside);
                }
            }

            token.ThrowIfCancellationRequested();
            ICheckoutQuarantine quarantine = files.Quarantine(layout, checkout.CheckoutName);
            Release(workspaceId, current, checkout, quarantine, token);
            try
            {
                quarantine.Remove();
                return new(true, [], outside);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return new(true, [], outside, "The repository was released. A moved checkout folder could not be removed.");
            }
        }, cancellationToken);
    }

    private void Release(Guid workspaceId, RepositoryLinkSnapshot snapshot, ManagedRepositoryCheckout checkout, ICheckoutQuarantine quarantine,
        CancellationToken cancellationToken)
    {
        try
        {
            if (storage.TryRelease(workspaceId, snapshot.Folder, checkout, cancellationToken))
            {
                return;
            }
        }
        catch (WorkspaceStorageException error) when (error.OutcomeUnknown)
        {
            // When the commit outcome cannot be read, the quarantined data must stay available for recovery.
            RepositoryLinkSnapshot? current = storage.Read(workspaceId, CancellationToken.None);
            if (current is not null && current.Checkouts.All(row => row.RepositoryId != checkout.RepositoryId))
            {
                return;
            }

            if (current?.Checkouts.Any(row => row.RepositoryId == checkout.RepositoryId) == true)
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

    private static WorkspaceWorktreeException Changed() => new("The repository changed. Refresh the repository list and try again.");
}

/// <summary>
/// Reports a released repository or the local work that still needs confirmation.
/// </summary>
/// <param name="Deleted">Whether the repository assignment was released.</param>
/// <param name="LocalWork">Local-only changes, commits or stashes that need approval.</param>
/// <param name="OutsideWorktrees">Names of outside worktrees left in place.</param>
/// <param name="CleanupError">Reason a moved directory could not be removed after the catalog committed.</param>
public sealed record RepositoryDeletionResult(bool Deleted, string[] LocalWork, string[] OutsideWorktrees, string? CleanupError = null);
