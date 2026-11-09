using Epic.Domain.Labs;

namespace Epic.Labs.Workspace;

/// <summary>
/// Keeps workspace setup independent of the catalog's storage provider.
/// </summary>
internal interface IWorkspaceRegistrationStore
{
    /// <summary>Identifies the workspaces and review destinations available in this installation.</summary>
    RegisteredWorkspace[] List(Guid organizationId);

    /// <summary>
    /// Commits the aggregate and checkout paths together and reconciles an identical retry.
    /// </summary>
    bool TryRegister(Epic.Domain.Labs.Workspace workspace, IReadOnlyDictionary<Guid, (string Path, string? ShortName)> checkouts, CancellationToken cancellationToken);
}
