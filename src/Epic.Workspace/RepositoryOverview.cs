using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Projects registered checkouts separately from the Git reads that supply their worktree statistics.
/// </summary>
public sealed class RepositoryOverview(IRepositoryLinkStorage storage, IWorkspaceCheckoutFiles files, IRepositoryWorktreeReader reader,
    CheckoutOperations operations)
{
    /// <summary>
    /// Lists the workspace, its checkout states and pending operations without starting Git.
    /// </summary>
    public WorkspaceRepositoryOverview List(Guid workspaceId, CancellationToken cancellationToken)
    {
        RepositoryLinkSnapshot snapshot = RepositorySelection.Read(storage, workspaceId, cancellationToken);
        var layout = WorkspaceLayout.TryCreate(snapshot.Folder);
        RepositoryOverviewEntry[] repositories = snapshot.Checkouts.Select(checkout =>
        {
            bool managed = checkout.StoredPath is null;
            bool exists = checkout.CheckoutPath is { } path && (managed && layout is not null
                ? files.IsManagedCheckout(layout, path)
                : files.IsCheckout(path));
            bool adopt = !managed && WorkingPath(layout, checkout.CheckoutName) is { } managedPath
                && files.IsManagedCheckout(layout!, managedPath);
            return new RepositoryOverviewEntry(checkout.RepositoryId, checkout.Name, checkout.CheckoutName, checkout.ShortName,
                managed ? "managed" : "external", exists ? "ready" : "missing", adopt, managed && checkout.CloneUrl is not null);
        }).ToArray();
        string[] untracked = layout is null ? [] : files.GitFolders(layout).Where(name => !snapshot.Checkouts.Any(checkout =>
            checkout.StoredPath is null && RepositorySelection.NameEquals(checkout.CheckoutName, name))).ToArray();
        return new(layout?.Folder, repositories, untracked, operations.Snapshot(workspaceId));
    }

    /// <summary>
    /// Reads one repository's worktrees and classifies which ones belong to the managed layout.
    /// </summary>
    public async Task<RepositoryOverviewWorktrees> WorktreesAsync(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken)
    {
        RepositoryLinkSnapshot snapshot = RepositorySelection.Read(storage, workspaceId, cancellationToken);
        ManagedRepositoryCheckout checkout = RepositorySelection.Checkout(snapshot, repositoryId);
        string path = checkout.CheckoutPath ?? throw new RepositoryChangesException("There is no local checkout for this repository.");
        var layout = WorkspaceLayout.TryCreate(snapshot.Folder);
        if (checkout.StoredPath is null && (layout is null || !files.IsManagedCheckout(layout, path)))
        {
            return new(null, false, []);
        }

        RepositoryWorktreeList worktrees = await reader.ListAsync(path, cancellationToken).ConfigureAwait(false);
        return new(worktrees.BaseRef, worktrees.Truncated, [.. worktrees.Worktrees.Select(tree => Row(files, layout, checkout, tree))]);
    }

    /// <summary>
    /// Projects Git statistics and the server's placement decision without exposing the checkout path.
    /// </summary>
    internal static OverviewWorktree Row(IWorkspaceCheckoutFiles files, WorkspaceLayout? layout, ManagedRepositoryCheckout checkout,
        RepositoryWorktreeStatistics statistics)
    {
        RepositoryWorktreeLocation location = statistics.Location;
        string placement = RepositorySelection.NameEquals(checkout.CheckoutPath, location.Path) ? "main"
            : layout is not null && files.IsManagedWorktree(layout, checkout.CheckoutName, location.Path) ? "managed" : "outside";
        return new(location.Id, location.Branch, placement, location.Missing, statistics.ChangedFiles, statistics.AddedLines,
            statistics.DeletedLines, statistics.CommitsAhead, statistics.Uncommitted, statistics.LastCommit, statistics.Author, statistics.StatsError);
    }

    private static string? WorkingPath(WorkspaceLayout? layout, string name) =>
        layout is not null && WorkspaceLayout.IsDirectoryName(name) ? layout.MainCheckoutPath(name) : null;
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
/// <param name="CanAdopt">Whether a matching managed checkout folder exists.</param>
/// <param name="CanClone">Whether the repository has a retained hosted clone address.</param>
public sealed record RepositoryOverviewEntry(Guid Id, string Name, string CheckoutName, string? ShortKey, string Placement, string State,
    bool CanAdopt, bool CanClone);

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
public sealed record OverviewWorktree(string Id, string? Branch, string Placement, bool Missing, int? ChangedFiles = null,
    int? AddedLines = null, int? DeletedLines = null, int? CommitsAhead = null, int? Uncommitted = null,
    string? LastCommit = null, string? Author = null, string? StatsError = null);
