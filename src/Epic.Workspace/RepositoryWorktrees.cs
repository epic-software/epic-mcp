using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Creates and removes worktrees through the assigned main checkout under the host's mutation lock.
/// </summary>
public sealed class RepositoryWorktrees(IRepositoryLinkStorage storage, IWorkspaceCheckoutFiles files, IRepositoryWorktreeReader reader,
    IRepositoryCheckoutWriter writer, IWorkspaceCheckoutOriginReader origins, CheckoutOperations operations) : IWorkspaceWorktrees
{
    /// <summary>
    /// Creates a managed worktree for an existing branch or a new branch at a local revision.
    /// </summary>
    public Task<OverviewWorktree> CreateAsync(Guid workspaceId, Guid repositoryId, string? branch, string? newBranch, string? from,
        CancellationToken cancellationToken)
    {
        bool existing = !string.IsNullOrWhiteSpace(branch) && newBranch is null && from is null;
        bool creating = branch is null && !string.IsNullOrWhiteSpace(newBranch) && !string.IsNullOrWhiteSpace(from);
        string? name = existing ? branch : newBranch;
        if (!(existing || creating) || name is null || name.Length > 256 || name.Any(char.IsControl)
            || from?.Length > 256 || from?.Any(char.IsControl) == true)
        {
            throw new WorkspaceWorktreeException("Enter an existing branch, or a new branch and a starting revision.");
        }

        return WriteAsync(workspaceId, repositoryId, async (layout, checkout, token) =>
        {
            string target = await writer.AddBranchAsync(layout, checkout.CheckoutName, name, from, token);
            RepositoryWorktreeLocation location = await FindCreatedAsync(checkout, target, token);
            return RepositoryOverview.Row(files, layout, checkout, new(location));
        }, cancellationToken);
    }

    /// <summary>
    /// Checks the current Git list before removing a managed worktree and asks for approval when it has changes.
    /// </summary>
    public Task<WorktreeRemoval> RemoveAsync(Guid workspaceId, Guid repositoryId, string worktreeId, bool discardChanges,
        CancellationToken cancellationToken) =>
        WriteAsync(workspaceId, repositoryId, async (layout, checkout, token) =>
        {
            RepositoryWorktreeLocation[] locations = await reader.LocationsAsync(checkout.CheckoutPath!, token);
            RepositoryWorktreeLocation location = locations.FirstOrDefault(tree => tree.Id == worktreeId)
                ?? throw new WorkspaceWorktreeException("This worktree no longer exists. Refresh the list.");
            if (!files.IsManagedWorktree(layout, checkout.CheckoutName, location.Path))
            {
                throw new WorkspaceWorktreeException("Only a managed worktree can be removed here.");
            }

            bool removed = await writer.RemoveAsync(layout, checkout.CheckoutName, location.Path, discardChanges, token);
            return new WorktreeRemoval(removed, !removed);
        }, cancellationToken);

    /// <summary>
    /// Checks that the managed checkout still has the verified origin, then creates the pinned review worktree.
    /// </summary>
    public async Task<WorkspaceReviewWorktree> OpenReviewAsync(Guid workspaceId, Guid repositoryId, WorkspaceReviewHead head,
        CancellationToken cancellationToken)
    {
        try
        {
            return await WriteAsync(workspaceId, repositoryId, async (layout, checkout, token) =>
            {
                string? origin = await origins.ReadAsync(checkout.CheckoutPath!, token);
                if (head.Number <= 0 || !string.Equals(origin, head.Origin, StringComparison.Ordinal))
                {
                    throw new WorkspaceWorktreeException("The checkout changed after the pull request was verified. Refresh it and try again.");
                }

                string target = await writer.AddReviewAsync(layout, checkout.CheckoutName, head, token);
                RepositoryWorktreeLocation location = await FindCreatedAsync(checkout, target, token);
                return new WorkspaceReviewWorktree(location.Id);
            }, cancellationToken);
        }
        catch (WorkspaceSetupException error)
        {
            throw new WorkspaceWorktreeException(error.Message);
        }
    }

    private Task<T> WriteAsync<T>(Guid workspaceId, Guid repositoryId, Func<WorkspaceLayout, ManagedRepositoryCheckout, CancellationToken, Task<T>> write,
        CancellationToken cancellationToken)
    {
        ManagedRepositoryCheckout first = RepositorySelection.Checkout(RepositorySelection.Read(storage, workspaceId, cancellationToken), repositoryId);
        return operations.RunAsync(workspaceId, first.CheckoutName, async token =>
        {
            RepositoryLinkSnapshot snapshot = RepositorySelection.Read(storage, workspaceId, token);
            ManagedRepositoryCheckout checkout = RepositorySelection.Checkout(snapshot, repositoryId);
            WorkspaceLayout layout = RepositorySelection.Layout(snapshot);
            if (checkout.StoredPath is not null || checkout.CheckoutPath is not { } path
                || checkout.CheckoutName != first.CheckoutName || !files.IsManagedCheckout(layout, path))
            {
                throw new WorkspaceWorktreeException("This operation needs an accessible managed checkout.");
            }

            try
            {
                return await write(layout, checkout, token);
            }
            catch (RepositoryChangesException error)
            {
                throw new WorkspaceWorktreeException(error.Message);
            }
        }, cancellationToken);
    }

    private async Task<RepositoryWorktreeLocation> FindCreatedAsync(ManagedRepositoryCheckout checkout, string path, CancellationToken cancellationToken)
    {
        RepositoryWorktreeLocation[] locations = await reader.LocationsAsync(checkout.CheckoutPath!, cancellationToken);
        return locations.FirstOrDefault(location => RepositorySelection.NameEquals(location.Path, path))
            ?? throw new WorkspaceWorktreeException("Git created the worktree but its registration could not be read. Refresh the repository list.");
    }
}

/// <summary>
/// Distinguishes a completed worktree removal from a request to discard uncommitted changes.
/// </summary>
/// <param name="Removed">Whether Git removed the worktree.</param>
/// <param name="HasUncommittedChanges">Whether another confirmation is required.</param>
public sealed record WorktreeRemoval(bool Removed, bool HasUncommittedChanges);
