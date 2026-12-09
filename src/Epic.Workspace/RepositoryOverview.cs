using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Projects registered checkouts separately from the Git reads that supply their worktree statistics.
/// </summary>
public sealed class RepositoryOverview(IWorkspaceCheckoutStore store, IWorkspaceCheckoutFiles files, IRepositoryWorktreeReader reader,
    TimeProvider clock)
{
    /// <summary>
    /// Lists the workspace, its checkout states and pending operations without starting Git.
    /// </summary>
    /// <remarks>The operations come from the same snapshot as the checkouts, so a link that just finished is not reported as both.</remarks>
    public WorkspaceRepositoryOverview List(Guid workspaceId, CancellationToken cancellationToken)
    {
        (WorkspaceCheckouts current, CheckoutOperation[] operations) = store.Read(
            checkouts => (RepositorySelection.Require(checkouts, workspaceId), checkouts.Operations(workspaceId)), cancellationToken);
        WorkspaceLayout? layout = current.Workspace.Layout;
        RepositoryOverviewEntry[] repositories = current.Repositories.Select(repository =>
        {
            WorkspaceRepository assignment = repository.Assignment!;
            bool managed = assignment.Placement.IsManaged;
            bool exists = current.Workspace.CheckoutPath(repository.Id) is { } path && (managed && layout is not null
                ? files.IsManagedCheckout(layout, path)
                : files.IsCheckout(path));
            bool adopt = !managed && WorkingPath(layout, assignment.CheckoutName) is { } managedPath
                && files.IsManagedCheckout(layout!, managedPath);
            return new RepositoryOverviewEntry(repository.Id, assignment.CheckoutName, assignment.CheckoutName, repository.ShortName,
                managed ? RepositoryPlacement.Managed : RepositoryPlacement.External,
                exists ? RepositoryCheckoutState.Ready : RepositoryCheckoutState.Missing, adopt, managed && HostedCheckoutOrigin.PinnedTarget(repository) is not null);
        }).ToArray();
        string[] untracked = layout is null ? [] : files.GitFolders(layout).Where(name => !current.Repositories.Any(repository =>
            repository.Assignment!.Placement.IsManaged && RepositorySelection.NameEquals(repository.Assignment.CheckoutName, name))).ToArray();
        return new(layout?.Folder, repositories, untracked, CheckoutOperations.Published(operations, clock.GetUtcNow()));
    }

    /// <summary>
    /// Reads one repository's worktrees and classifies which ones belong to the managed layout.
    /// </summary>
    public async Task<RepositoryOverviewWorktrees> WorktreesAsync(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken, bool includeOutside = true)
    {
        WorkspaceCheckouts current = store.Read(checkouts => RepositorySelection.Require(checkouts, workspaceId), cancellationToken);
        GitRepository repository = RepositorySelection.Repository(current, repositoryId);
        WorkspaceRepository assignment = repository.Assignment!;
        string path = current.Workspace.CheckoutPath(repository.Id)
            ?? throw new RepositoryChangesException("There is no local checkout for this repository.");
        WorkspaceLayout? layout = current.Workspace.Layout;
        if (assignment.Placement.IsManaged && (layout is null || !files.IsManagedCheckout(layout, path)))
        {
            return new(null, false, []);
        }

        RepositoryWorktreeList worktrees = await reader.ListAsync(path, cancellationToken, includeOutside ? null
            : location => Placement(files, layout, assignment.CheckoutName, path, location) != WorktreePlacement.Outside).ConfigureAwait(false);
        return new(worktrees.BaseRef, worktrees.Truncated,
            [.. worktrees.Worktrees.Select(tree => Row(files, layout, assignment.CheckoutName, path, tree))]);
    }

    /// <summary>
    /// Projects Git statistics and the server's placement decision without exposing the checkout path.
    /// </summary>
    /// <param name="files">Recognizes managed worktrees below the workspace folder.</param>
    /// <param name="layout">The workspace layout, or null when no usable folder is chosen.</param>
    /// <param name="checkoutName">Checkout name of the repository in the workspace.</param>
    /// <param name="checkoutPath">Path of the main checkout, or null when it has none.</param>
    /// <param name="statistics">Git location and counts of one worktree.</param>
    /// <returns>The table row, placed as the main checkout, a managed worktree or a worktree outside the workspace folder.</returns>
    internal static OverviewWorktree Row(IWorkspaceCheckoutFiles files, WorkspaceLayout? layout, string checkoutName, string? checkoutPath,
        RepositoryWorktreeStatistics statistics)
    {
        RepositoryWorktreeLocation location = statistics.Location;
        WorktreePlacement placement = Placement(files, layout, checkoutName, checkoutPath, location);
        return new(location.Id, location.Branch, placement, location.Missing, statistics.ChangedFiles, statistics.AddedLines,
            statistics.DeletedLines, statistics.CommitsAhead, statistics.Uncommitted, statistics.LastCommit, statistics.Author, statistics.StatsError)
        {
            CanForget = placement != WorktreePlacement.Main && location.CanForget,
            ForgetBlockedReason = location.ForgetBlockedReason,
        };
    }

    private static WorktreePlacement Placement(IWorkspaceCheckoutFiles files, WorkspaceLayout? layout,
        string checkoutName, string? checkoutPath, RepositoryWorktreeLocation location) =>
        string.Equals(checkoutPath, location.Path, StringComparison.Ordinal) ? WorktreePlacement.Main
            : layout is not null && files.IsManagedWorktree(layout, checkoutName, location.Path) ? WorktreePlacement.Managed
            : WorktreePlacement.Outside;

    private static string? WorkingPath(WorkspaceLayout? layout, string name) =>
        layout is not null && WorkspaceLayout.IsManagedCheckoutName(name) ? layout.MainCheckoutPath(name) : null;
}

/// <summary>
/// Supplies a cheap read of a workspace's repository overview.
/// </summary>
/// <param name="Folder">Normalized workspace folder, or null when unset or invalid.</param>
/// <param name="Repositories">Tracked repositories with their checkout placement and disk state.</param>
/// <param name="Untracked">Checkout names of clones that still need to be synchronized.</param>
/// <param name="Operations">Pending operations and last failures for this workspace.</param>
public sealed record WorkspaceRepositoryOverview(string? Folder, RepositoryOverviewEntry[] Repositories, string[] Untracked,
    CheckoutOperationState[] Operations);

/// <summary>
/// Identifies one tracked repository in the overview.
/// </summary>
/// <param name="Id">Persistent repository identity.</param>
/// <param name="Name">Display name in the catalog.</param>
/// <param name="CheckoutName">Directory name also used to correlate pending operations.</param>
/// <param name="ShortKey">Optional compact label.</param>
/// <param name="Placement">Whether the main checkout is managed or external.</param>
/// <param name="State">Whether the checkout is ready or missing.</param>
/// <param name="CanAdopt">Whether a same-named managed clone exists and can be checked for adoption.</param>
/// <param name="CanClone">Whether the repository has a retained hosted clone address.</param>
public sealed record RepositoryOverviewEntry(Guid Id, string Name, string CheckoutName, string? ShortKey, RepositoryPlacement Placement,
    RepositoryCheckoutState State, bool CanAdopt, bool CanClone);

/// <summary>
/// Tells where the main checkout of a tracked repository lives.
/// </summary>
public enum RepositoryPlacement
{
    /// <summary>
    /// Below the workspace folder, under the repository's checkout name.
    /// </summary>
    Managed,

    /// <summary>
    /// At a path of its own, outside the workspace folder's layout.
    /// </summary>
    External
}

/// <summary>
/// Tells whether the main checkout of a tracked repository is on disk.
/// </summary>
public enum RepositoryCheckoutState
{
    /// <summary>
    /// A checkout is at the place the repository resolves to.
    /// </summary>
    Ready,

    /// <summary>
    /// No checkout is there, or the repository resolves to no local path.
    /// </summary>
    Missing
}

/// <summary>
/// Supplies a repository's comparison and one table of worktrees.
/// </summary>
/// <param name="BaseRef">Local name of the default branch, if available.</param>
/// <param name="Truncated">Whether the table is limited to the first 50 worktrees.</param>
/// <param name="Worktrees">Main checkout first, then its linked worktrees.</param>
public sealed record RepositoryOverviewWorktrees(string? BaseRef, bool Truncated, OverviewWorktree[] Worktrees);

/// <summary>
/// Supplies one worktree table row and its action identity.
/// </summary>
/// <param name="Id">Opaque worktree identity.</param>
/// <param name="Branch">Local branch name, or null for a detached head.</param>
/// <param name="Placement">Main checkout, managed worktree or outside worktree.</param>
/// <param name="Missing">Whether the registered worktree has vanished.</param>
/// <param name="ChangedFiles">Number of tracked files that differ from the merge base.</param>
/// <param name="AddedLines">Number of text lines added since the merge base.</param>
/// <param name="DeletedLines">Number of text lines removed since the merge base.</param>
/// <param name="CommitsAhead">Number of commits present only on this worktree's side of the comparison.</param>
/// <param name="Uncommitted">Number of files with uncommitted changes.</param>
/// <param name="LastCommit">Committer timestamp in ISO 8601 format.</param>
/// <param name="Author">Head commit author.</param>
/// <param name="StatsError">User-safe reason when some counts are unavailable.</param>
public sealed record OverviewWorktree(string Id, string? Branch, WorktreePlacement Placement, bool Missing, int? ChangedFiles = null,
    int? AddedLines = null, int? DeletedLines = null, int? CommitsAhead = null, int? Uncommitted = null,
    string? LastCommit = null, string? Author = null, string? StatsError = null)
{
    /// <summary>
    /// Indicates that an authorized operator can remove the stale Git registration.
    /// </summary>
    public bool CanForget { get; init; }

    /// <summary>
    /// Explains any Git restriction on removing a missing registration.
    /// </summary>
    public string? ForgetBlockedReason { get; init; }
}

/// <summary>
/// Tells what a worktree is to the repository's checkout in the workspace.
/// </summary>
public enum WorktreePlacement
{
    /// <summary>
    /// The main checkout itself.
    /// </summary>
    Main,

    /// <summary>
    /// A worktree in the workspace folder's worktrees of this checkout, which Epic may remove.
    /// </summary>
    Managed,

    /// <summary>
    /// A worktree anywhere else, which Epic lists and leaves alone.
    /// </summary>
    Outside
}
