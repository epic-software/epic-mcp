using Epic.Labs.Workspace.Domain;

namespace Epic.Labs.Workspace;

/// <summary>
/// Keeps workspace setup independent of the catalog's storage provider.
/// </summary>
internal interface IWorkspaceRegistrationStore
{
    /// <summary>
    /// Resolves a checkout only when it belongs to the workspace and installation.
    /// </summary>
    string? CheckoutPath(Guid organizationId, Guid workspaceId, Guid repositoryId);

    /// <summary>Identifies the workspaces and review destinations available in this installation.</summary>
    RegisteredWorkspace[] List(Guid organizationId);

    /// <summary>
    /// Commits the aggregate and checkout paths together and reconciles an identical retry.
    /// </summary>
    bool TryRegister(Epic.Labs.Workspace.Domain.Workspace workspace, IReadOnlyDictionary<Guid, (string Path, string? ShortName)> checkouts, CancellationToken cancellationToken);
}
