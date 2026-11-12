using Epic.Labs.Workspace.Domain;

namespace Epic.Labs.Workspace.Persistence;

/// <summary>
/// Keeps the module's setup contracts private while reusing the operational checkout catalog.
/// </summary>
internal sealed class WorkspaceRegistrationAdapter(Epic.Infra.Sql.WorkspaceRegistrationStore store) : IWorkspaceRegistrationStore
{
    /// <inheritdoc/>
    public string? CheckoutPath(Guid organizationId, Guid workspaceId, Guid repositoryId) =>
        store.CheckoutPath(organizationId, workspaceId, repositoryId);

    /// <inheritdoc/>
    public RegisteredWorkspace[] List(Guid organizationId) => store.List(organizationId)
        .Select(workspace => new RegisteredWorkspace(workspace.Id, workspace.Code, workspace.Name,
            workspace.Repositories.Select(repository => new RegisteredRepository(repository.Id, repository.Name, repository.ShortKey)).ToArray()))
        .ToArray();

    /// <inheritdoc/>
    public bool TryRegister(Epic.Labs.Workspace.Domain.Workspace workspace, IReadOnlyDictionary<Guid, (string Path, string? ShortName)> checkouts,
        CancellationToken cancellationToken) => store.TryRegister(workspace, checkouts, cancellationToken);
}
