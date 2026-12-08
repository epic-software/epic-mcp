using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Links repositories by publishing verified clones before recording their workspace assignments.
/// </summary>
public sealed class RepositoryLinking(IRepositoryLinkStorage storage, IWorkspaceCheckoutFiles files, IWorkspaceProviderConnections connections,
    IWorkspaceHostedRepositories hosted, CheckoutOperations operations, IRepositoryCheckoutWriter writer, RepositorySync sync)
{
    /// <summary>
    /// Resolves one provider repository and starts its initial clone.
    /// </summary>
    public async Task<CheckoutOperationState> LinkAsync(Guid workspaceId, Guid? connectionId, string? locator, string? url,
        string name, string? shortKey, CancellationToken cancellationToken)
    {
        if (!WorkspaceLayout.IsDirectoryName(name) || name[0] == '.')
        {
            throw new WorkspaceWorktreeException("Choose a portable checkout name that does not start with a period.");
        }

        RepositoryLinkSnapshot current = RepositorySelection.Read(storage, workspaceId, cancellationToken);
        WorkspaceLayout layout = RepositorySelection.Layout(current);
        (WorkspaceProviderConnection Endpoint, string Locator) source = Source(workspaceId, connectionId, locator, url, cancellationToken);
        ResolvedHostedRepository resolved = await hosted.ResolveAsync(source.Endpoint, source.Locator, cancellationToken);
        GitRepository candidate = Candidate(source.Endpoint, resolved, shortKey);
        RepositoryLinkStatus admission = storage.CheckLink(workspaceId, layout, name, candidate, cancellationToken);
        if (admission != RepositoryLinkStatus.Ready)
        {
            throw new WorkspaceWorktreeException(RepositorySync.Failure(admission));
        }

        return operations.Start(workspaceId, name, "linking", async token =>
        {
            await writer.CloneAsync(layout, name, resolved.CloneUrl, token);
            RepositoryLinkResult assigned = await sync.TrackAsync(workspaceId, layout, name, candidate, token);
            if (assigned.Status is not (RepositoryLinkStatus.Linked or RepositoryLinkStatus.AlreadyLinked))
            {
                throw new WorkspaceWorktreeException(RepositorySync.Failure(assigned.Status));
            }
        });
    }

    /// <summary>
    /// Recreates a missing managed clone while preserving its repository identity and assignment.
    /// </summary>
    public CheckoutOperationState Clone(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken)
    {
        RepositoryLinkSnapshot current = RepositorySelection.Read(storage, workspaceId, cancellationToken);
        WorkspaceLayout layout = RepositorySelection.Layout(current);
        ManagedRepositoryCheckout checkout = RepositorySelection.Checkout(current, repositoryId);
        if (checkout.StoredPath is not null || checkout.CloneUrl is null || checkout.CheckoutPath is not { } path)
        {
            throw new WorkspaceWorktreeException("This repository has no hosted source for a managed replacement clone.");
        }

        if (files.IsCheckout(path))
        {
            throw new WorkspaceWorktreeException("The repository already has a local checkout.");
        }

        return operations.Start(workspaceId, checkout.CheckoutName, "cloning",
            token => writer.CloneAsync(layout, checkout.CheckoutName, checkout.CloneUrl, token));
    }

    /// <summary>
    /// Uses an existing managed clone in place of a retained external checkout.
    /// </summary>
    public Task<bool> AdoptAsync(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken)
    {
        RepositoryLinkSnapshot current = RepositorySelection.Read(storage, workspaceId, cancellationToken);
        WorkspaceLayout layout = RepositorySelection.Layout(current);
        ManagedRepositoryCheckout checkout = RepositorySelection.Checkout(current, repositoryId);
        return operations.RunAsync(workspaceId, checkout.CheckoutName, token =>
        {
            if (checkout.StoredPath is null || !files.IsManagedCheckout(layout, layout.MainCheckoutPath(checkout.CheckoutName)))
            {
                throw new WorkspaceWorktreeException("No matching clone is available in the workspace repositories folder.");
            }

            return Task.FromResult(storage.TryAdopt(workspaceId, layout, checkout, token) ? true
                : throw new WorkspaceWorktreeException("The repository changed. Refresh the repository list and try again."));
        }, cancellationToken);
    }

    private (WorkspaceProviderConnection Endpoint, string Locator) Source(Guid workspaceId, Guid? connectionId, string? locator,
        string? url, CancellationToken cancellationToken)
    {
        if (connectionId is { } id && !string.IsNullOrWhiteSpace(locator) && string.IsNullOrWhiteSpace(url))
        {
            return (connections.Find(workspaceId, id, cancellationToken)
                ?? throw new WorkspaceWorktreeException("This provider connection is unavailable in the selected workspace."), locator);
        }

        if (connectionId is null && string.IsNullOrWhiteSpace(locator) && Uri.TryCreate(url, UriKind.Absolute, out Uri? address))
        {
            HostedRepositoryAddress parsed = hosted.ParseAddress(address);
            return (connections.Register(workspaceId, parsed.Provider, parsed.ServiceUrl, cancellationToken)
                ?? throw new WorkspaceWorktreeException("This workspace is not available on this Epic host."), parsed.Locator);
        }

        throw new WorkspaceWorktreeException("Choose one provider repository or enter its HTTPS repository URL.");
    }

    private static GitRepository Candidate(WorkspaceProviderConnection endpoint, ResolvedHostedRepository repository, string? shortKey)
    {
        bool gitHub = endpoint.Provider == "GitHub";
        var connection = new ProviderConnection(endpoint.Id, WorkspaceCatalogScope.OrganizationId,
            gitHub ? RemoteProvider.GitHub : RemoteProvider.AzureDevOps, endpoint.ServiceUrl);
        var candidate = new GitRepository(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId,
            gitHub ? RepositoryOrigin.GitHub : RepositoryOrigin.AzureDevOps, string.IsNullOrWhiteSpace(shortKey) ? null : shortKey);
        candidate.LinkHostedRemote(repository.CloneUrl, connection, repository.Locator,
            new(repository.Identity.Provider, repository.Identity.Organization, repository.Identity.NativeRepositoryId));
        return candidate;
    }
}
