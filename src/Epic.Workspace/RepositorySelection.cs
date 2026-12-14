using Epic.Workspace.Domain;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.Workspace;

/// <summary>
/// Resolves repository operations against one authorized catalog snapshot.
/// </summary>
internal static class RepositorySelection
{
    /// <summary>
    /// Loads the workspace with its repositories, or refuses operations outside the accessible catalog.
    /// </summary>
    internal static WorkspaceCheckouts Require(IWorkspaceCheckoutReader reader, Guid workspaceId) =>
        reader.Find(workspaceId) ?? throw new WorkspaceSetupException("This workspace is not available on this Epic host.");

    /// <summary>
    /// Selects one repository assigned to the loaded workspace.
    /// </summary>
    internal static GitRepository Repository(WorkspaceCheckouts checkouts, Guid repositoryId) =>
        checkouts.Find(repositoryId) ?? throw new WorkspaceSetupException("This repository is not registered in the selected workspace.");

    /// <summary>
    /// Requires a usable workspace folder for a managed checkout operation.
    /// </summary>
    internal static WorkspaceLayout Layout(WorkspaceAggregate workspace) =>
        workspace.Layout ?? throw new WorkspaceSetupException("Choose a workspace folder in Settings first.");

    /// <summary>
    /// Loads the workspace again and finds the assignment the caller acted on, so a write holds only while that is still what is stored.
    /// </summary>
    /// <param name="reader">The reader of the operation that is about to store a change.</param>
    /// <param name="seen">The workspace as the caller read it before it looked at the disk.</param>
    /// <param name="assignment">The assignment of that read that the caller acted on.</param>
    /// <returns>
    /// The workspace as it is now with the repository that still holds the same assignment, or null when the
    /// workspace is no longer available, its folder changed, or the assignment was released, renamed or placed elsewhere.
    /// </returns>
    internal static HeldAssignment? Unchanged(IWorkspaceCheckoutReader reader, WorkspaceCheckouts seen, WorkspaceRepository assignment) =>
        reader.Find(seen.Workspace.Id) is { } now
        && NameEquals(now.Workspace.Folder, seen.Workspace.Folder)
        && now.Workspace.HasUnusableFolder == seen.Workspace.HasUnusableFolder
        && now.Find(assignment.RepositoryId) is { Assignment: { } held } repository
        && string.Equals(held.CheckoutName, assignment.CheckoutName, StringComparison.Ordinal)
        && held.Placement == assignment.Placement
            ? new(now.Workspace, repository, held)
            : null;

    /// <summary>
    /// Compares host filesystem names and published paths with the host's case rule.
    /// </summary>
    internal static bool NameEquals(string? left, string? right) => string.Equals(left, right, WorkspaceLayout.NameComparison);
}

/// <summary>
/// Holds an assignment that a write found unchanged, on the aggregates of that write.
/// </summary>
/// <param name="Workspace">The workspace as the write loaded it.</param>
/// <param name="Repository">The repository that holds the assignment.</param>
/// <param name="Assignment">The live assignment, to change through the workspace and then store.</param>
internal sealed record HeldAssignment(WorkspaceAggregate Workspace, GitRepository Repository, WorkspaceRepository Assignment);
