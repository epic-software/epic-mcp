using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Creates and removes worktrees through the assigned main checkout under the host's mutation lock.
/// </summary>
public sealed class RepositoryWorktrees(IWorkspaceCheckoutStore store, IWorkspaceCheckoutFiles files, IRepositoryWorktreeReader reader,
    IRepositoryCheckoutWriter writer, IWorkspaceCheckoutOriginReader origins, CheckoutOperations operations) : IWorkspaceWorktrees
{
    /// <summary>
    /// Creates a managed worktree for an existing branch or a new branch at a local revision.
    /// </summary>
    /// <param name="command">The workspace, the repository and the validated branch selection.</param>
    /// <param name="cancellationToken">Stops the storage read and the Git worktree operation.</param>
    /// <returns>The table row of the created worktree.</returns>
    /// <exception cref="WorkspaceSetupException">The workspace or repository is not available, or no folder is chosen.</exception>
    /// <exception cref="WorkspaceWorktreeException">The checkout is not an accessible managed checkout, or Git failed.</exception>
    public Task<OverviewWorktree> CreateAsync(CreateWorktree command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        BranchSelection branch = command.Branch;
        return WriteAsync(command.WorkspaceId, command.RepositoryId, async (layout, checkoutName, checkoutPath, _, token) =>
        {
            string target = await writer.AddBranchAsync(layout, checkoutName, branch.Name, branch.From, token);
            RepositoryWorktreeLocation? location = await ReadCreationAsync(checkoutPath, target, token).ConfigureAwait(false);
            return RepositoryOverview.Row(files, layout, checkoutName, checkoutPath, location is not null
                ? new(location)
                : new(new(RepositoryWorktreeLocation.IdForPath(target), target, branch.Name, false),
                    StatsError: "The worktree was created. Refresh to read its registration."));
        }, cancellationToken);
    }

    /// <summary>
    /// Checks the current Git list before removing a managed worktree and asks for approval when it has changes.
    /// </summary>
    public Task<WorktreeRemoval> RemoveAsync(Guid workspaceId, Guid repositoryId, string worktreeId, string? confirmation,
        CancellationToken cancellationToken) =>
        WriteAsync(workspaceId, repositoryId, async (layout, checkoutName, checkoutPath, locations, token) =>
        {
            RepositoryWorktreeLocation location = RepositoryWorktreeLocation.Resolve(locations, worktreeId)
                ?? throw new WorkspaceWorktreeException("This worktree no longer exists. Refresh the list.");
            if (location.Missing || !files.IsManagedWorktree(layout, checkoutName, location.Path))
            {
                throw new WorkspaceWorktreeException("Only a managed worktree can be removed here.");
            }

            CheckoutDeletionInspection report = await reader.InspectDeletionAsync(checkoutPath, [location], false, token).ConfigureAwait(false);
            if (report.ConfirmationRequired(workspaceId, repositoryId, worktreeId, confirmation) is { } receipt)
            {
                return new WorktreeRemoval(false, report.LocalWork, receipt);
            }

            CheckoutDeletionInspection? changed = null;
            bool removed = await writer.RemoveAsync(layout, checkoutName, location.Path, report.LocalWork.Length > 0, token,
                report.Directories[location.Path], async () =>
                {
                    CheckoutDeletionInspection current = await reader.InspectDeletionAsync(checkoutPath, [location], false, token).ConfigureAwait(false);
                    if (string.Equals(report.Fingerprint, current.Fingerprint, StringComparison.Ordinal))
                    {
                        return true;
                    }

                    changed = current;
                    return false;
                }).ConfigureAwait(false);
            if (changed is not null)
            {
                return new WorktreeRemoval(false, changed.LocalWork, changed.Receipt(workspaceId, repositoryId, worktreeId));
            }

            return removed ? new WorktreeRemoval(true, [])
                : throw new WorkspaceWorktreeException("Git declined to remove the worktree. Refresh and check its current state.");
        }, cancellationToken);

    /// <summary>
    /// Forgets a stale Git registration under the checkout lock without removing working files.
    /// </summary>
    public Task<WorktreeRemoval> ForgetMissingAsync(Guid workspaceId, Guid repositoryId, string worktreeId, string? confirmation,
        CancellationToken cancellationToken) =>
        WriteAsync(workspaceId, repositoryId, async (layout, checkoutName, checkoutPath, locations, token) =>
        {
            if (RepositoryWorktreeLocation.Resolve(locations, worktreeId) is not { CanForget: true } location
                || RepositorySelection.NameEquals(location.Path, checkoutPath))
            {
                throw new WorkspaceWorktreeException("This worktree is no longer eligible for removal as a missing entry. Refresh the list.");
            }

            CheckoutDeletionInspection inspection = await writer.InspectMissingAsync(layout, checkoutName, location, token).ConfigureAwait(false);
            if (inspection.ConfirmationRequired(workspaceId, repositoryId, worktreeId, confirmation) is { } receipt)
            {
                return new WorktreeRemoval(false, inspection.LocalWork, receipt);
            }

            MissingWorktreeRemovalStatus result = await writer.ForgetMissingAsync(layout, checkoutName, location, inspection.Fingerprint, token)
                .ConfigureAwait(false);
            if (result == MissingWorktreeRemovalStatus.Changed)
            {
                CheckoutDeletionInspection current = await writer.InspectMissingAsync(layout, checkoutName, location, token).ConfigureAwait(false);
                return new WorktreeRemoval(false, current.LocalWork, current.Receipt(workspaceId, repositoryId, worktreeId));
            }

            return new WorktreeRemoval(true, [])
            {
                CleanupError = result == MissingWorktreeRemovalStatus.CleanupPending
                    ? "The entry was removed. Epic will retry cleaning up its Git metadata on the next authorized refresh."
                    : null,
            };
        }, cancellationToken);

    /// <summary>
    /// Checks that the managed checkout still has the verified origin, then creates the pinned review worktree.
    /// </summary>
    public async Task<WorkspaceReviewWorktree> OpenReviewAsync(Guid workspaceId, Guid repositoryId, WorkspaceReviewHead head,
        CancellationToken cancellationToken)
    {
        try
        {
            return await WriteAsync(workspaceId, repositoryId, async (layout, checkoutName, checkoutPath, _, token) =>
            {
                string? origin = await origins.ReadAsync(checkoutPath, token);
                if (head.Number <= 0 || !string.Equals(origin, head.Origin, StringComparison.Ordinal))
                {
                    throw new WorkspaceWorktreeException("The checkout changed after the pull request was verified. Refresh it and try again.");
                }

                string target = await writer.AddReviewAsync(layout, checkoutName, head, token);
                RepositoryWorktreeLocation? location = await ReadCreationAsync(checkoutPath, target, token).ConfigureAwait(false);
                return new WorkspaceReviewWorktree(location?.Id ?? RepositoryWorktreeLocation.IdForPath(target));
            }, cancellationToken);
        }
        catch (WorkspaceSetupException error)
        {
            throw new WorkspaceWorktreeException(error.Message, error);
        }
    }

    /// <summary>
    /// Runs a Git write on the managed main checkout under the checkout's operation lock.
    /// </summary>
    /// <param name="workspaceId">The workspace that holds the repository.</param>
    /// <param name="repositoryId">The repository whose main checkout the write goes through.</param>
    /// <param name="write">The Git write. It receives the layout, checkout name, main checkout path and current worktree registrations.</param>
    /// <param name="cancellationToken">Stops the storage reads and the write.</param>
    /// <returns>What the write returned.</returns>
    private Task<T> WriteAsync<T>(Guid workspaceId, Guid repositoryId, Func<WorkspaceLayout, string, string, RepositoryWorktreeLocation[], CancellationToken, Task<T>> write,
        CancellationToken cancellationToken)
    {
        string firstName = store.Read(checkouts => RepositorySelection.Repository(RepositorySelection.Require(checkouts, workspaceId), repositoryId)
            .Assignment!.CheckoutName, cancellationToken);
        return operations.RunAsync(workspaceId, firstName, async token =>
        {
            WorkspaceCheckouts current = store.Read(checkouts => RepositorySelection.Require(checkouts, workspaceId), token);
            GitRepository repository = RepositorySelection.Repository(current, repositoryId);
            WorkspaceRepository assignment = repository.Assignment!;
            WorkspaceLayout layout = RepositorySelection.Layout(current.Workspace);
            if (!assignment.Placement.IsManaged || current.Workspace.CheckoutPath(repository.Id) is not { } path
                || assignment.CheckoutName != firstName || !files.IsManagedCheckout(layout, path))
            {
                throw new WorkspaceWorktreeException("This operation needs an accessible managed checkout.");
            }

            try
            {
                // Creation also needs a readable registration to return an identity after Git writes.
                RepositoryWorktreeLocation[] locations = await reader.LocationsAsync(path, token);
                return await write(layout, assignment.CheckoutName, path, locations, token);
            }
            catch (RepositoryChangesException error)
            {
                throw new WorkspaceWorktreeException(error.Message, error);
            }
        }, cancellationToken);
    }

    private async Task<RepositoryWorktreeLocation?> ReadCreationAsync(string checkoutPath, string path, CancellationToken cancellationToken)
    {
        try
        {
            RepositoryWorktreeLocation[] locations = await reader.LocationsAsync(checkoutPath, cancellationToken).ConfigureAwait(false);
            return locations.FirstOrDefault(location => RepositorySelection.NameEquals(location.Path, path));
        }
        catch (RepositoryChangesException)
        {
            // The writer already confirmed Git created the target. Its opaque identity is derived from that target.
            return null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }
}

/// <summary>
/// Asks for a managed worktree of one repository in a workspace.
/// </summary>
/// <param name="WorkspaceId">The workspace that holds the repository.</param>
/// <param name="RepositoryId">The repository whose main checkout gets the worktree.</param>
/// <param name="Branch">The branch the worktree opens, already validated.</param>
public sealed record CreateWorktree(Guid WorkspaceId, Guid RepositoryId, BranchSelection Branch);

/// <summary>
/// Names the branch a new worktree opens: an existing branch, or a new branch and the revision it starts from.
/// </summary>
/// <remarks>Only <see cref="Parse"/> creates one, so every instance passed the branch rule.</remarks>
public sealed record BranchSelection
{
    private BranchSelection(string name, string? from)
    {
        Name = name;
        From = from;
    }

    /// <summary>
    /// The branch the worktree opens: the existing branch, or the branch to create.
    /// </summary>
    public string Name { get; }

    /// <summary>
    /// The local revision a new branch starts from, or null when the worktree opens an existing branch.
    /// </summary>
    public string? From { get; }

    /// <summary>
    /// Reads the branch selection from the tool's flat arguments.
    /// </summary>
    /// <param name="branch">An existing branch, given alone.</param>
    /// <param name="newBranch">A new branch, given together with <paramref name="from"/> and without <paramref name="branch"/>.</param>
    /// <param name="from">The local revision the new branch starts from.</param>
    /// <returns>The selection of an existing branch or of a new branch with its start.</returns>
    /// <exception cref="WorkspaceWorktreeException">
    /// Neither or both forms are given, a required value is blank, or a value is longer than 256 characters or holds a control character.
    /// </exception>
    public static BranchSelection Parse(string? branch, string? newBranch, string? from)
    {
        bool existing = !string.IsNullOrWhiteSpace(branch) && newBranch is null && from is null;
        bool creating = branch is null && !string.IsNullOrWhiteSpace(newBranch) && !string.IsNullOrWhiteSpace(from);
        string? name = existing ? branch : newBranch;
        if (!(existing || creating) || name is null || name.Length > 256 || name.Any(char.IsControl)
            || from?.Length > 256 || from?.Any(char.IsControl) == true)
        {
            throw new WorkspaceWorktreeException("Enter an existing branch, or a new branch and a starting revision.");
        }

        return new(name, from);
    }
}

/// <summary>
/// Distinguishes a completed worktree removal from a request to discard uncommitted changes.
/// </summary>
/// <param name="Removed">Whether Git removed the worktree.</param>
/// <param name="LocalWork">Local work the caller must confirm discarding.</param>
/// <param name="Confirmation">The receipt to resubmit after explicitly confirming this preview.</param>
public sealed record WorktreeRemoval(bool Removed, string[] LocalWork, string? Confirmation = null)
{
    /// <summary>
    /// Warns when the registration was removed but Git metadata could not be fully cleaned up.
    /// </summary>
    public string? CleanupError { get; init; }
}
