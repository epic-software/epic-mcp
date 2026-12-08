using System.Security.Cryptography;
using System.Text.Json;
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
internal sealed class SqliteWorkspaceHostedRemoteStore(WorkspaceUnitOfWork work, WorkspaceAccess access, IWorkspaceCheckoutFiles? files) : IWorkspaceHostedRemoteStore
{
    /// <summary>
    /// Reads an authorized checkout path and its retained remote state from the same SQLite snapshot.
    /// </summary>
    public HostedCheckoutSnapshot? ReadCheckout(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken) =>
        access.Allows(workspaceId)
            ? work.Read(db => ReadCheckout(db, workspaceId, repositoryId), cancellationToken)
            : null;

    private HostedCheckoutSnapshot? ReadCheckout(WorkspaceDbContext db, Guid workspaceId, Guid repositoryId)
    {
        if (FindCheckoutPath(db, workspaceId, repositoryId) is not { } path)
        {
            return null;
        }

        RepositoryRemoteRow[] retained = Remotes(db, repositoryId);
        return new HostedCheckoutSnapshot(path, RemoteState(retained))
        {
            HostedRepositories = retained.Where(row => row.ConnectionId is not null)
                .Select(row => CatalogRowMapper.ToHosted(row.ConnectionId, row.RepositoryLocator, row.ProviderIdentity)).ToArray()
        };
    }

    /// <inheritdoc />
    public HostedBindOutcome TryBind(Guid workspaceId, Guid repositoryId, HostedCheckoutSnapshot checkout, Guid connectionId,
        HostedRemoteIdentity observed, CancellationToken cancellationToken) =>
        access.Allows(workspaceId)
            ? work.Write(db => Bind(db, workspaceId, repositoryId, checkout, connectionId, observed), cancellationToken)
            : HostedBindOutcome.Rejected;

    // Checks what only the store can know (the checkout path and the endpoint still exist), rebuilds the
    // repository from its retained remotes and writes back what the aggregate decided.
    private HostedBindOutcome Bind(WorkspaceDbContext db, Guid workspaceId, Guid repositoryId, HostedCheckoutSnapshot checkout, Guid connectionId,
        HostedRemoteIdentity observed)
    {
        Guid organization = WorkspaceCatalogScope.OrganizationId;
        string? currentPath = FindCheckoutPath(db, workspaceId, repositoryId);
        if (!string.Equals(currentPath, checkout.Path, StringComparison.Ordinal))
        {
            return HostedBindOutcome.Changed;
        }

        RepositoryRemoteRow[] retained = Remotes(db, repositoryId);
        if (RemoteState(retained) != checkout.RemoteState)
        {
            return HostedBindOutcome.Changed;
        }

        // Only an endpoint of this workspace can host its checkout, so another workspace's endpoint is no endpoint here.
        ProviderConnectionRow? endpoint = ProviderConnectionStore.LinkedTo(db, workspaceId).SingleOrDefault(row =>
            row.ConnectionId == connectionId && row.OrganizationId == organization);
        // A hosted remote whose provider identity was never resolved cannot be compared with the observed one.
        if (endpoint is null || retained.Any(row => row.ConnectionId.HasValue && row.ProviderIdentity is null))
        {
            return HostedBindOutcome.Rejected;
        }

        (GitRepository repository, ProviderConnection connection) = Rehydrate(db, repositoryId, organization, retained, endpoint);
        if (!repository.TryPinHostedRemote(observed.CloneUrl, connection, observed.Locator, ToIdentity(observed.Identity)!))
        {
            return HostedBindOutcome.Rejected;
        }

        // The aggregate keeps a retained remote in its position, so a row and its remote share an index.
        for (int index = 0; index < repository.Remotes.Count; index++)
        {
            RepositoryRemote remote = repository.Remotes[index];
            string? identity = remote.HostedTarget?.Identity is { } pinned
                ? StoredProviderIdentity.Write(new ProviderRepositoryDto(pinned.Provider, pinned.Organization, pinned.NativeRepositoryId))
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

        return HostedBindOutcome.Bound;
    }

    private static (GitRepository Repository, ProviderConnection Endpoint) Rehydrate(WorkspaceDbContext db, Guid repositoryId, Guid organization,
        RepositoryRemoteRow[] retained, ProviderConnectionRow endpoint)
    {
        RepositoryRow repositoryRow = db.Repositories.SingleOrDefault(row => row.RepositoryId == repositoryId && row.OrganizationId == organization)
            ?? throw new InvalidDataException("A retained Workspace checkout has no repository.");
        try
        {
            var repository = new GitRepository(repositoryId, organization, repositoryRow.Origin, ownerWorkspaceId: repositoryRow.OwnerWorkspaceId);
            foreach (RepositoryRemoteRow row in retained)
            {
                repository.RestoreRemote(new Uri(row.CloneUrl), row.ConnectionId, row.RepositoryLocator, ToIdentity(StoredProviderIdentity.Read(row.ProviderIdentity)));
            }

            return (repository, new ProviderConnection(endpoint.ConnectionId, endpoint.OrganizationId, endpoint.Provider, new Uri(endpoint.ServiceUrl)));
        }
        catch (Exception error) when (error is WorkspaceRuleException or ArgumentException or UriFormatException)
        {
            throw new InvalidDataException("A retained Workspace repository or endpoint is invalid.", error);
        }
    }

    private static RepositoryRemoteRow[] Remotes(WorkspaceDbContext db, Guid repositoryId) =>
        db.RepositoryRemotes.Where(row => row.RepositoryId == repositoryId).OrderBy(row => row.Ordinal).ToArray();

    private static string RemoteState(RepositoryRemoteRow[] rows) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            rows.Select(row => new { row.Ordinal, row.ConnectionId, row.CloneUrl, row.RepositoryLocator, row.ProviderIdentity }))));

    private string? FindCheckoutPath(WorkspaceDbContext db, Guid workspaceId, Guid repositoryId)
    {
        StoredCheckout? checkout = new RepositoryStore(db).FindCheckout(WorkspaceCatalogScope.OrganizationId, workspaceId, repositoryId);
        string? path = PublishedCheckoutPath.From(checkout);
        if (checkout is { Path: null } && path is not null
            && (WorkspaceLayout.TryCreate(checkout.WorkspaceFolder) is not { } layout || files?.IsManagedCheckout(layout, path) != true))
        {
            return null;
        }

        return path;
    }

    private static RepositoryIdentity? ToIdentity(ProviderRepositoryDto? identity) => identity is null
        ? null
        : new(identity.Provider, identity.Organization, identity.NativeRepositoryId);
}
