using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Resolves repository operations against one authorized catalog snapshot.
/// </summary>
internal static class RepositorySelection
{
    /// <summary>
    /// Opens the workspace or refuses operations outside the accessible catalog.
    /// </summary>
    internal static RepositoryLinkSnapshot Read(IRepositoryLinkStorage storage, Guid workspaceId, CancellationToken cancellationToken) =>
        storage.Read(workspaceId, cancellationToken) ?? throw new WorkspaceSetupException("This workspace is not available on this Epic host.");

    /// <summary>
    /// Selects one repository assigned to the workspace.
    /// </summary>
    internal static ManagedRepositoryCheckout Checkout(RepositoryLinkSnapshot snapshot, Guid repositoryId) =>
        snapshot.Checkouts.FirstOrDefault(checkout => checkout.RepositoryId == repositoryId)
        ?? throw new WorkspaceSetupException("This repository is not registered in the selected workspace.");

    /// <summary>
    /// Requires a valid workspace folder for a managed checkout operation.
    /// </summary>
    internal static WorkspaceLayout Layout(RepositoryLinkSnapshot snapshot) =>
        WorkspaceLayout.TryCreate(snapshot.Folder) ?? throw new WorkspaceSetupException("Choose a workspace folder in Settings first.");

    /// <summary>
    /// Compares host filesystem names and published paths with the host's case rule.
    /// </summary>
    internal static bool NameEquals(string? left, string? right) => string.Equals(left, right,
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
