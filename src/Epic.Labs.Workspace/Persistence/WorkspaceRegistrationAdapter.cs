using Epic.Domain.Labs;

namespace Epic.Labs.Workspace.Persistence;

/// <summary>
/// Keeps the module's setup contracts private while reusing the operational checkout catalog.
/// </summary>
internal sealed class WorkspaceRegistrationAdapter(Epic.Infra.Sql.WorkspaceRegistrationStore store) : IWorkspaceRegistrationStore
{
    /// <inheritdoc/>
    public bool HasWorkspaces() => store.HasWorkspaces();

    /// <inheritdoc/>
    public RegisteredWorkspace? ReadSingleWorkspace() => store.ReadSingleWorkspace() is { } workspace
        ? new(workspace.Id, workspace.Code, workspace.Name) : null;

    /// <inheritdoc/>
    public bool TryRegister(Epic.Domain.Labs.Workspace workspace, IReadOnlyDictionary<Guid, (string Path, string? ShortName)> checkouts,
        CancellationToken cancellationToken) => store.TryRegister(workspace, checkouts, cancellationToken);
}
