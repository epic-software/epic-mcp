using Epic.Infra.Sqlite;

namespace Epic.Database.Maintenance;

/// <summary>
/// Defines the workspace ownership path and deletion order for the Workspace catalog.
/// </summary>
internal static class WorkspaceCatalogRows
{
    private const string RepositoryWorkspace = "(SELECT OwnerWorkspaceId FROM Repositories WHERE RepositoryId = @.RepositoryId)";

    /// <summary>
    /// Lists dependents before their principals.
    /// </summary>
    internal static IReadOnlyList<WorkspaceOwnedTable> Tables { get; } =
    [
        new("WorkspaceCheckoutOperations"),
        new("WorkspaceCheckoutLinks"),
        new("WorkspaceCheckoutDeletions"),
        new("WorkspaceRecentSelections"),
        new("WorkspaceContextBindings"),
        new("WorkspaceProviderConnections"),
        new("WorkspaceRepositories"),
        new("RepositoryRemotes", RepositoryWorkspace),
        new("Repositories", "@.OwnerWorkspaceId"),
        new("Workspaces"),
    ];
}
