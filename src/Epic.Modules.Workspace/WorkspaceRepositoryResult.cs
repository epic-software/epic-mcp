using System.ComponentModel;
using System.Text.Json.Serialization;
using Epic.Workspace;

namespace Epic.Modules.Workspace;

/// <summary>
/// Declares what workspace_repositories_list returns: the repositories a workspace tracks, the clones it does not
/// track yet, the outstanding checkout operations and what the caller may change.
/// </summary>
/// <param name="Folder">Workspace folder if configured and valid.</param>
/// <param name="Repositories">Tracked workspace repositories.</param>
/// <param name="Untracked">Discovered checkouts not assigned to the workspace yet.</param>
/// <param name="Operations">Pending operations and their last safe failures.</param>
/// <param name="CanWrite">Whether the caller may change workspace state.</param>
/// <param name="CanCheckout">Whether the caller may write to managed checkouts.</param>
internal sealed record WorkspaceRepositoriesResult(
    [property: Description("Folder of the workspace; null when none is chosen or the stored folder cannot be used.")] string? Folder,
    [property: Description("Repositories the workspace tracks.")] IReadOnlyList<RepositoryEntryResult> Repositories,
    [property: Description("Folder names of clones in the workspace folder that no managed checkout uses yet. workspace_repositories_sync tracks them.")] IReadOnlyList<string> Untracked,
    [property: Description("Clones that are running and the last failure per checkout name.")] IReadOnlyList<CheckoutOperationResult> Operations,
    [property: Description("True when the caller may change workspace state.")] bool CanWrite,
    [property: Description("True when the caller may write to managed checkouts.")] bool CanCheckout)
{
    /// <summary>
    /// Projects the overview and adds what the caller may do.
    /// </summary>
    /// <param name="overview">The overview the use case read.</param>
    /// <param name="canWrite">Whether the caller may change workspace state.</param>
    /// <param name="canCheckout">Whether the caller may write to managed checkouts.</param>
    /// <returns>The overview as the Repositories page reads it.</returns>
    internal static WorkspaceRepositoriesResult From(WorkspaceRepositoryOverview overview, bool canWrite, bool canCheckout) =>
        new(overview.Folder, [.. overview.Repositories.Select(RepositoryEntryResult.From)], overview.Untracked,
            [.. overview.Operations.Select(CheckoutOperationResult.From)], canWrite, canCheckout);
}

/// <summary>
/// Describes one tracked repository in the overview.
/// </summary>
/// <param name="Id">Persistent repository identity.</param>
/// <param name="Name">Display name in the catalog.</param>
/// <param name="CheckoutName">Directory name also used to correlate pending operations.</param>
/// <param name="ShortKey">Optional compact label.</param>
/// <param name="Placement">Whether the main checkout is managed or external.</param>
/// <param name="State">Whether the checkout is ready or missing.</param>
/// <param name="CanAdopt">Whether a same-named managed clone exists and can be checked for adoption.</param>
/// <param name="CanClone">Whether the repository has a retained hosted clone address.</param>
internal sealed record RepositoryEntryResult(
    [property: Description("ID of the repository. Pass it as repositoryId to the repository tools.")] Guid Id,
    [property: Description("Display name of the repository in the workspace.")] string Name,
    [property: Description("Directory name of the checkout. A checkout operation reports under the same name.")] string CheckoutName,
    [property: Description("Compact label of the repository; null when it has none.")] string? ShortKey,
    [property: Description("Where the main checkout lives: managed below the workspace folder, or external at a path of its own.")] RepositoryPlacementName Placement,
    [property: Description("Whether the main checkout is on disk: ready or missing.")] RepositoryStateName State,
    [property: Description("True when the checkout is external and a clone of the same name is in the workspace folder. Check it with workspace_repository_adoption_preview.")] bool CanAdopt,
    [property: Description("True when the checkout is managed and the repository has a hosted address that repository_clone can clone from.")] bool CanClone)
{
    /// <summary>
    /// Projects one overview entry.
    /// </summary>
    /// <param name="entry">The entry the use case read.</param>
    /// <returns>The entry as the Repositories page reads it.</returns>
    internal static RepositoryEntryResult From(RepositoryOverviewEntry entry) =>
        new(entry.Id, entry.Name, entry.CheckoutName, entry.ShortKey, Wire(entry.Placement), Wire(entry.State), entry.CanAdopt, entry.CanClone);

    private static RepositoryPlacementName Wire(RepositoryPlacement placement) => placement switch
    {
        RepositoryPlacement.Managed => RepositoryPlacementName.Managed,
        RepositoryPlacement.External => RepositoryPlacementName.External,
        _ => throw new ArgumentOutOfRangeException(nameof(placement), placement, "The placement has no wire name.")
    };

    private static RepositoryStateName Wire(RepositoryCheckoutState state) => state switch
    {
        RepositoryCheckoutState.Ready => RepositoryStateName.Ready,
        RepositoryCheckoutState.Missing => RepositoryStateName.Missing,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "The checkout state has no wire name.")
    };
}

/// <summary>
/// Declares what workspace_repository_link and repository_clone return, and one outstanding operation in the
/// overview: a clone that runs, or the last failure for its checkout name.
/// </summary>
/// <param name="CheckoutName">The catalog name used to correlate this operation with the eventual checkout.</param>
/// <param name="State">The linking, cloning or failed state.</param>
/// <param name="Error">The reason the most recent attempt failed, when available.</param>
/// <param name="SourceKey">The stable candidate key for a Link operation.</param>
internal sealed record CheckoutOperationResult(
    [property: Description("Checkout name the operation runs for. The repository appears under it in workspace_repositories_list when the clone is tracked.")] string CheckoutName,
    [property: Description("linking while a repository is cloned to be tracked, cloning while a missing managed clone is replaced, failed when the last attempt did not finish.")] CheckoutOperationStateName State,
    [property: Description("Reason the last attempt failed; null unless state is failed.")] string? Error,
    [property: Description("Stable candidate key shared with workspace_repository_candidates_list; null for replacement clones.")] string? SourceKey)
{
    /// <summary>
    /// Projects the state of one checkout operation.
    /// </summary>
    /// <param name="operation">The state the host holds for the operation.</param>
    /// <returns>The state as a polling client reads it.</returns>
    internal static CheckoutOperationResult From(CheckoutOperationState operation) =>
        new(operation.CheckoutName, Wire(operation.State), operation.Error, operation.SourceKey);

    private static CheckoutOperationStateName Wire(CheckoutOperationStatus status) => status switch
    {
        CheckoutOperationStatus.Linking => CheckoutOperationStateName.Linking,
        CheckoutOperationStatus.Cloning => CheckoutOperationStateName.Cloning,
        CheckoutOperationStatus.Failed => CheckoutOperationStateName.Failed,
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, "The operation state has no wire name.")
    };
}

/// <summary>
/// Declares what repository_worktrees_list returns: the comparison base and one table of worktrees.
/// </summary>
/// <param name="BaseRef">Local name of the default branch, if available.</param>
/// <param name="Truncated">Whether the table is limited to the first 50 worktrees.</param>
/// <param name="Worktrees">Main checkout first, then its linked worktrees.</param>
internal sealed record RepositoryWorktreesResult(
    [property: Description("Default branch the counts compare against, for example origin/main; null when it is not available.")] string? BaseRef,
    [property: Description("True when the list is limited to the first 50 worktrees.")] bool Truncated,
    [property: Description("The main checkout first, then its linked worktrees.")] IReadOnlyList<RepositoryWorktreeResult> Worktrees)
{
    /// <summary>
    /// Projects the worktrees of one repository.
    /// </summary>
    /// <param name="worktrees">The table the use case read.</param>
    /// <returns>The table as the Repositories page reads it.</returns>
    internal static RepositoryWorktreesResult From(RepositoryOverviewWorktrees worktrees) =>
        new(worktrees.BaseRef, worktrees.Truncated, [.. worktrees.Worktrees.Select(RepositoryWorktreeResult.From)]);
}

/// <summary>
/// Declares what repository_worktree_create returns, and one row of repository_worktrees_list.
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
internal sealed record RepositoryWorktreeResult(
    [property: Description("Opaque ID of the worktree. Pass it as worktreeId to the worktree and changes tools.")] string Id,
    [property: Description("Local branch checked out in the worktree; null for a detached head.")] string? Branch,
    [property: Description("main for the main checkout, managed for a worktree in the workspace folder, outside for a worktree anywhere else.")] WorktreePlacementName Placement,
    [property: Description("True when Git still lists the worktree but its folder is gone.")] bool Missing,
    [property: Description("Tracked files that differ from the merge base; null when not counted.")] int? ChangedFiles,
    [property: Description("Text lines added since the merge base; null when not counted.")] int? AddedLines,
    [property: Description("Text lines removed since the merge base; null when not counted.")] int? DeletedLines,
    [property: Description("Commits only on this worktree's side of the comparison; null when not counted.")] int? CommitsAhead,
    [property: Description("Files with uncommitted changes; null when not counted.")] int? Uncommitted,
    [property: Description("Committer time of the head commit as an ISO 8601 date and time; null when not read.")] string? LastCommit,
    [property: Description("Author of the head commit; null when not read.")] string? Author,
    [property: Description("Reason some counts are unavailable; null when every count was read.")] string? StatsError)
{
    /// <summary>
    /// Indicates that the missing worktree's Git registration can be removed.
    /// </summary>
    public bool CanForget { get; init; }

    /// <summary>
    /// Explains a Git restriction on removing a missing registration.
    /// </summary>
    public string? ForgetBlockedReason { get; init; }

    /// <summary>
    /// Projects one worktree row.
    /// </summary>
    /// <param name="worktree">The row the use case composed.</param>
    /// <returns>The row as the Repositories page reads it.</returns>
    internal static RepositoryWorktreeResult From(OverviewWorktree worktree) =>
        new(worktree.Id, worktree.Branch, Wire(worktree.Placement), worktree.Missing, worktree.ChangedFiles, worktree.AddedLines,
            worktree.DeletedLines, worktree.CommitsAhead, worktree.Uncommitted, worktree.LastCommit, worktree.Author, worktree.StatsError)
        { CanForget = worktree.CanForget, ForgetBlockedReason = worktree.ForgetBlockedReason };

    private static WorktreePlacementName Wire(WorktreePlacement placement) => placement switch
    {
        WorktreePlacement.Main => WorktreePlacementName.Main,
        WorktreePlacement.Managed => WorktreePlacementName.Managed,
        WorktreePlacement.Outside => WorktreePlacementName.Outside,
        _ => throw new ArgumentOutOfRangeException(nameof(placement), placement, "The worktree placement has no wire name.")
    };
}

/// <summary>
/// Confirms that the repository now uses the managed clone.
/// </summary>
/// <param name="Adopted">Whether the assignment now resolves to the managed clone.</param>
internal sealed record RepositoryAdoptionResult(
    [property: Description("True when the repository now uses the clone in the workspace folder.")] bool Adopted);

/// <summary>
/// Names where the main checkout of a repository lives; the wire names are lower case.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<RepositoryPlacementName>))]
internal enum RepositoryPlacementName
{
    /// <summary>
    /// Below the workspace folder.
    /// </summary>
    [JsonStringEnumMemberName("managed")]
    Managed,

    /// <summary>
    /// At a path of its own.
    /// </summary>
    [JsonStringEnumMemberName("external")]
    External
}

/// <summary>
/// Names whether the main checkout of a repository is on disk; the wire names are lower case.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<RepositoryStateName>))]
internal enum RepositoryStateName
{
    /// <summary>
    /// The checkout is on disk.
    /// </summary>
    [JsonStringEnumMemberName("ready")]
    Ready,

    /// <summary>
    /// No checkout is on disk.
    /// </summary>
    [JsonStringEnumMemberName("missing")]
    Missing
}

/// <summary>
/// Names what a worktree is to the checkout it belongs to; the wire names are lower case.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<WorktreePlacementName>))]
internal enum WorktreePlacementName
{
    /// <summary>
    /// The main checkout.
    /// </summary>
    [JsonStringEnumMemberName("main")]
    Main,

    /// <summary>
    /// A worktree in the workspace folder.
    /// </summary>
    [JsonStringEnumMemberName("managed")]
    Managed,

    /// <summary>
    /// A worktree anywhere else.
    /// </summary>
    [JsonStringEnumMemberName("outside")]
    Outside
}

/// <summary>
/// Names what a checkout operation is doing or how it ended; the wire names are lower case.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<CheckoutOperationStateName>))]
internal enum CheckoutOperationStateName
{
    /// <summary>
    /// A repository is being cloned to be tracked.
    /// </summary>
    [JsonStringEnumMemberName("linking")]
    Linking,

    /// <summary>
    /// A missing managed clone is being replaced.
    /// </summary>
    [JsonStringEnumMemberName("cloning")]
    Cloning,

    /// <summary>
    /// The last attempt failed.
    /// </summary>
    [JsonStringEnumMemberName("failed")]
    Failed
}
