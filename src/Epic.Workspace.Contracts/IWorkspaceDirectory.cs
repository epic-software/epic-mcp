namespace Epic.Workspace.Contracts;

/// <summary>
/// Keeps workspace selection independent of repository and provider lookup.
/// </summary>
public interface IWorkspaceDirectory
{
    /// <summary>
    /// Lists the visible destinations in display order.
    /// </summary>
    Task<IReadOnlyList<WorkspaceSummary>> ListAsync(Guid? organizationId, CancellationToken cancellationToken);

    /// <summary>
    /// Hides an excluded workspace in the same way as an unknown one.
    /// </summary>
    Task<WorkspaceSummary?> FindAsync(Guid workspaceId, CancellationToken cancellationToken);
}

/// <summary>
/// Provides the entire tool result from one consistent read, including workspaces without checkouts.
/// </summary>
public interface IWorkspaceCatalogReader
{
    /// <summary>
    /// Applies both organization and installation limits before returning any destination.
    /// </summary>
    Task<WorkspaceCatalogEntry[]> ReadAsync(Guid organizationId, CancellationToken cancellationToken);
}

/// <summary>
/// Groups the public repository labels with their visible destination.
/// </summary>
public sealed record WorkspaceCatalogEntry(WorkspaceSummary Workspace, CatalogCheckout[] Repositories);

/// <summary>
/// Keeps checkout paths and remote assignments private to the installation.
/// </summary>
public sealed record CatalogCheckout(Guid Id, string Name, string? ShortName);
