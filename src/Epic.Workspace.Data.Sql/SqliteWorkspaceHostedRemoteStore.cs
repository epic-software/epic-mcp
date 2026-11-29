using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql.RowMappers;
using Epic.Workspace.Data.Sql.Rows;
using Epic.Workspace.Data.Sql.StoredFormats;
using Epic.Workspace.Data.Sql.Stores;
using Epic.Workspace.Domain;

namespace Epic.Workspace.Data.Sql;

/// <summary>
/// Persists the origin admitted by the Workspace use case and the GitRepository aggregate.
/// </summary>
internal sealed class SqliteWorkspaceHostedRemoteStore(WorkspaceUnitOfWork work, WorkspaceAccess access) : IWorkspaceHostedRemoteStore
{
    /// <inheritdoc />
    public string? CheckoutPath(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken) =>
        access.Allows(workspaceId)
            ? work.ReadWithStorageOutcome(db => FindCheckoutPath(db, workspaceId, repositoryId), cancellationToken)
            : null;

    /// <inheritdoc />
    public bool TryBind(Guid workspaceId, Guid repositoryId, string checkoutPath, Guid connectionId, HostedRemoteIdentity observed,
        CancellationToken cancellationToken)
        => access.Allows(workspaceId) && work.WriteWithStorageOutcome(db =>
            Bind(db, workspaceId, repositoryId, checkoutPath, connectionId, observed), cancellationToken);

    // Checks what only the store can know (the checkout path and the endpoint still exist), rebuilds the
    // repository from its retained remotes and writes back what the aggregate decided.
    private static bool Bind(WorkspaceDbContext db, Guid workspaceId, Guid repositoryId, string checkoutPath, Guid connectionId,
        HostedRemoteIdentity observed)
    {
        Guid organization = WorkspaceCatalogScope.OrganizationId;
        string? currentPath = FindCheckoutPath(db, workspaceId, repositoryId);
        if (!string.Equals(currentPath, checkoutPath, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        {
            return false;
        }

        ProviderConnectionRow? endpoint = db.ProviderConnections.SingleOrDefault(row =>
            row.ConnectionId == connectionId && row.OrganizationId == organization);
        RepositoryRemoteRow[] retained = db.RepositoryRemotes.Where(row => row.RepositoryId == repositoryId).OrderBy(row => row.Ordinal).ToArray();
        // A hosted remote whose provider identity was never resolved cannot be compared with the observed one.
        if (endpoint is null || retained.Any(row => row.ConnectionId.HasValue && row.ProviderIdentity is null))
        {
            return false;
        }

        var repository = new GitRepository(repositoryId, organization);
        foreach (RepositoryRemoteRow row in retained)
        {
            repository.RestoreRemote(new Uri(row.CloneUrl), row.ConnectionId, row.RepositoryLocator, ToIdentity(StoredProviderIdentity.Read(row.ProviderIdentity)));
        }

        var connection = new ProviderConnection(endpoint.ConnectionId, endpoint.OrganizationId, Enum.Parse<RemoteProvider>(endpoint.Provider),
            new Uri(endpoint.ServiceUrl));
        if (!repository.TryPinHostedRemote(observed.CloneUrl, connection, observed.Locator, ToIdentity(observed.Identity)!))
        {
            return false;
        }

        // The aggregate keeps a retained remote in its position, so a row and its remote share an index.
        for (int index = 0; index < repository.Remotes.Count; index++)
        {
            RepositoryRemote remote = repository.Remotes[index];
            string? identity = remote.HostedTarget is { } target
                ? StoredProviderIdentity.Write(new ProviderRepositoryDto(target.Identity.Provider, target.Identity.Organization, target.Identity.NativeRepositoryId))
                : null;
            if (index < retained.Length)
            {
                retained[index].CloneUrl = remote.CloneUrl.AbsoluteUri;
                retained[index].RepositoryLocator = remote.HostedTarget?.RepositoryLocator;
                retained[index].ProviderIdentity = identity;
                continue;
            }

            db.RepositoryRemotes.Add(new RepositoryRemoteRow
            {
                RepositoryId = repositoryId,
                OrganizationId = organization,
                Ordinal = retained.Length == 0 ? index : checked(retained[^1].Ordinal + 1 + index - retained.Length),
                CloneUrl = remote.CloneUrl.AbsoluteUri,
                ConnectionId = remote.HostedTarget?.ConnectionId,
                RepositoryLocator = remote.HostedTarget?.RepositoryLocator,
                ProviderIdentity = identity
            });
        }

        return true;
    }

    private static string? FindCheckoutPath(WorkspaceDbContext db, Guid workspaceId, Guid repositoryId) =>
        PublishedCheckoutPath.From(new RepositoryStore(db).FindCheckoutPath(WorkspaceCatalogScope.OrganizationId, workspaceId, repositoryId));

    private static RepositoryIdentity? ToIdentity(ProviderRepositoryDto? identity) => identity is null
        ? null
        : new(identity.Provider, identity.Organization, identity.NativeRepositoryId);
}
