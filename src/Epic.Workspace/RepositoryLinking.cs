using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Links repositories by publishing verified clones before recording their workspace assignments.
/// </summary>
/// <param name="store">Loads the workspace with its checkouts and stores a changed placement.</param>
/// <param name="tracking">Decides whether a clone can be assigned, and assigns it.</param>
/// <param name="files">Tells whether a checkout or a managed clone is on disk.</param>
/// <param name="connections">Finds or registers the provider endpoint a repository is reached through.</param>
/// <param name="hosted">Resolves a repository at its provider.</param>
/// <param name="operations">Admits one operation per checkout name at a time and lets the host run the clones that outlive a request.</param>
/// <param name="writer">Clones into the workspace folder.</param>
/// <param name="origins">Reads the existing clone's origin for adoption.</param>
/// <param name="originResolvers">Resolves a hosted clone's origin through the same provider adapters used for binding.</param>
public sealed class RepositoryLinking(IWorkspaceCheckoutStore store, RepositoryTracking tracking, IWorkspaceCheckoutFiles files,
    IWorkspaceProviderConnections connections, IWorkspaceHostedRepositories hosted, CheckoutOperations operations,
    IRepositoryCheckoutWriter writer, IWorkspaceCheckoutOriginReader origins,
    IEnumerable<IWorkspaceHostedRepositoryResolver>? originResolvers = null)
{
    private readonly CheckoutLinkRecovery _recovery = new(store, files, operations);

    /// <summary>
    /// Resolves one provider repository and starts its initial clone.
    /// </summary>
    /// <param name="command">The workspace, the repository to clone and the name of its checkout.</param>
    /// <param name="cancellationToken">Stops admission. The host owns the clone once it is accepted.</param>
    /// <returns>The accepted operation, to be followed through the repository overview.</returns>
    /// <exception cref="WorkspaceWorktreeException">
    /// The checkout name is not a portable name without a leading period, the provider connection is not
    /// available to the workspace, the name or the repository is taken, or an operation on that name is running.
    /// </exception>
    /// <exception cref="WorkspaceSetupException">The workspace is unavailable on this host or has no usable folder.</exception>
    /// <exception cref="WorkspaceProviderException">The provider does not resolve the repository.</exception>
    /// <exception cref="WorkspaceStorageException">The workspace cannot be read.</exception>
    public async Task<CheckoutOperationState> LinkAsync(LinkRepository command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        Guid workspaceId = command.WorkspaceId;
        string name = command.CheckoutName;
        if (!WorkspaceLayout.IsDirectoryName(name) || name[0] == '.')
        {
            throw new WorkspaceWorktreeException("Choose a portable checkout name that does not start with a period.");
        }

        WorkspaceCheckouts current = store.Read(reader => RepositorySelection.Require(reader, workspaceId), cancellationToken);
        WorkspaceLayout layout = RepositorySelection.Layout(current.Workspace);
        (WorkspaceProviderConnection Endpoint, string Locator) source = Source(workspaceId, command.Source, cancellationToken);
        ResolvedHostedRepository resolved = await hosted.ResolveAsync(source.Endpoint, source.Locator, cancellationToken);
        ProviderConnection connection = store.Read(reader => reader.FindConnection(workspaceId, source.Endpoint.Id), cancellationToken)
            ?? throw new WorkspaceWorktreeException(RepositorySync.Failure(RepositoryLinkStatus.Changed));
        GitRepository candidate = RepositoryTracking.HostedCandidate(connection, resolved, command.ShortKey);
        RepositoryLinkStatus admission = tracking.Check(workspaceId, layout, name, candidate, cancellationToken);
        if (admission != RepositoryLinkStatus.Ready)
        {
            throw new WorkspaceWorktreeException(RepositorySync.Failure(admission));
        }

        // Join by the scoped provider identity so a rename does not start a competing clone.
        string subject = $"{connection.Id:N}:{resolved.Identity.NativeRepositoryId}";
        return operations.Start(workspaceId, name, CheckoutOperationKind.Link, subject, async (operation, token) =>
        {
            CheckoutLinkIntent? pending = store.Read(reader => CheckoutLinkRecovery.Find(reader, workspaceId, name), token);
            if (pending is not null)
            {
                if (!CheckoutLinkRecovery.Matches(pending, name, candidate))
                {
                    throw new WorkspaceWorktreeException(CheckoutLinkRecovery.PendingMessage);
                }

                switch (_recovery.Inspect(layout, pending))
                {
                    case CheckoutLinkDestination.Verified:
                        _ = _recovery.Complete(operation, layout, pending, token);
                        return;
                    case CheckoutLinkDestination.Conflict:
                        throw new WorkspaceWorktreeException(CheckoutLinkRecovery.PendingMessage);
                }
            }

            GitRepository stagedCandidate = pending is null ? candidate
                : RepositoryTracking.HostedCandidate(connection, resolved, command.ShortKey, pending.RepositoryId);
            CheckoutLinkIntent? publication = null;
            await writer.CloneAsync(layout, name, resolved.CloneUrl, operation.Id, token, publish =>
            {
                publication = _recovery.Prepare(operation, layout, stagedCandidate, pending, token);
                operations.PublishClone(operation, layout, publish, token);
            }).ConfigureAwait(false);
            _ = _recovery.Complete(operation, layout, publication
                ?? throw new WorkspaceWorktreeException("The checkout writer did not seal the cloned repository."), token);
        }, cancellationToken, layout);
    }

    /// <summary>
    /// Releases an interrupted link after the operator has moved its checkout to safety.
    /// </summary>
    public Task<bool> AbandonAsync(Guid workspaceId, string checkoutName, CancellationToken cancellationToken) =>
        _recovery.AbandonAsync(workspaceId, checkoutName, cancellationToken);

    /// <summary>
    /// Recreates a missing managed clone while preserving its repository identity and assignment.
    /// </summary>
    /// <param name="workspaceId">The workspace the repository is assigned to.</param>
    /// <param name="repositoryId">The repository whose clone is missing.</param>
    /// <param name="cancellationToken">Stops admission. The host owns the clone once it is accepted.</param>
    /// <returns>The accepted operation, to be followed through the repository overview.</returns>
    /// <exception cref="WorkspaceWorktreeException">
    /// The checkout is external, the repository has no hosted HTTPS address, a checkout is on disk already,
    /// or an operation on that name is running.
    /// </exception>
    /// <exception cref="WorkspaceSetupException">The workspace or the repository is unavailable, or the workspace has no usable folder.</exception>
    /// <exception cref="WorkspaceStorageException">The workspace cannot be read.</exception>
    public CheckoutOperationState Clone(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken)
    {
        WorkspaceCheckouts current = store.Read(reader => RepositorySelection.Require(reader, workspaceId), cancellationToken);
        WorkspaceLayout layout = RepositorySelection.Layout(current.Workspace);
        GitRepository repository = RepositorySelection.Repository(current, repositoryId);
        WorkspaceRepository assignment = repository.Assignment!;
        if (!assignment.Placement.IsManaged || PinnedTarget(repository) is not { } source
            || current.Workspace.CheckoutPath(repositoryId) is not { } path)
        {
            throw new WorkspaceWorktreeException("This repository has no hosted source for a managed replacement clone.");
        }

        if (files.IsCheckout(path))
        {
            throw new WorkspaceWorktreeException("The repository already has a local checkout.");
        }

        string name = assignment.CheckoutName;
        return operations.Start(workspaceId, name, CheckoutOperationKind.Clone, repositoryId.ToString("N"), async (operation, token) =>
        {
            WorkspaceProviderConnection connection = RequireConnection(workspaceId, source, token);
            ResolvedHostedRepository resolved = await hosted.ResolveByIdAsync(connection, source.Identity!.NativeRepositoryId, token).ConfigureAwait(false);
            VerifyIdentity(source, resolved.Identity);
            if (store.Read(reader => RepositorySelection.Unchanged(reader, current, assignment), token) is not { } live
                || PinnedTarget(live.Repository) != source)
            {
                throw new WorkspaceWorktreeException("The repository changed. Refresh the repository list and try again.");
            }

            await writer.CloneAsync(layout, name, resolved.CloneUrl, operation.Id, token,
                publish => operations.PublishClone(operation, layout, publish, token)).ConfigureAwait(false);
        }, cancellationToken, layout);
    }

    /// <summary>
    /// Uses an existing managed clone in place of a retained external checkout.
    /// </summary>
    /// <param name="workspaceId">The workspace the repository is assigned to.</param>
    /// <param name="repositoryId">The repository whose checkout is external.</param>
    /// <param name="cancellationToken">Stops before the placement is stored.</param>
    /// <returns>True once the assignment resolves to the clone in the workspace folder.</returns>
    /// <exception cref="WorkspaceWorktreeException">
    /// The checkout is managed already, no complete clone of that name is in the workspace folder, the
    /// assignment changed after it was read, or an operation on that name is running.
    /// </exception>
    /// <exception cref="WorkspaceSetupException">The workspace or the repository is unavailable, or the workspace has no usable folder.</exception>
    /// <exception cref="WorkspaceStorageException">The workspace cannot be read or written.</exception>
    public Task<bool> AdoptAsync(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken)
    {
        WorkspaceCheckouts current = store.Read(reader => RepositorySelection.Require(reader, workspaceId), cancellationToken);
        WorkspaceLayout layout = RepositorySelection.Layout(current.Workspace);
        GitRepository repository = RepositorySelection.Repository(current, repositoryId);
        WorkspaceRepository observed = repository.Assignment!;
        string name = observed.CheckoutName;
        CheckoutPlacement placement = observed.Placement;
        return operations.RunAsync(workspaceId, name, async token =>
        {
            string path = layout.MainCheckoutPath(name);
            if (placement.IsManaged || !files.IsManagedCheckout(layout, path))
            {
                throw new WorkspaceWorktreeException("No matching clone is available in the workspace repositories folder.");
            }

            string? observedOrigin = await origins.ReadAsync(path, token).ConfigureAwait(false);
            if (PinnedTarget(repository) is { } source && observedOrigin is not null)
            {
                WorkspaceProviderConnection connection = RequireConnection(workspaceId, source, token);
                HostedRemoteIdentity observation = await HostedCheckoutOrigin.ResolveAsync(originResolvers ?? [], connection, observedOrigin, token)
                    .ConfigureAwait(false) ?? throw UnverifiedOrigin();
                VerifyIdentity(source, observation.Identity);
            }
            else if (repository.IsHosted || repository.PrimaryRemote is not { } remote
                || !Uri.TryCreate(observedOrigin, UriKind.Absolute, out Uri? localOrigin) || remote.CloneUrl != localOrigin)
            {
                throw UnverifiedOrigin();
            }

            if (!string.Equals(observedOrigin, await origins.ReadAsync(path, token).ConfigureAwait(false), StringComparison.Ordinal))
            {
                throw UnverifiedOrigin();
            }

            // The clone was judged against what was read above, so the write holds only while that is still what is stored.
            bool adopted = store.Write(writer =>
            {
                if (RepositorySelection.Unchanged(writer, current, observed) is not { } held
                    || !SameOrigin(held.Repository.PrimaryRemote, repository.PrimaryRemote))
                {
                    return false;
                }

                writer.SavePlacement(held.Workspace.Adopt(repositoryId));
                return true;
            }, token);
            return adopted ? true
                : throw new WorkspaceWorktreeException("The repository changed. Refresh the repository list and try again.");
        }, cancellationToken);
    }

    private (WorkspaceProviderConnection Endpoint, string Locator) Source(Guid workspaceId, RepositorySource source,
        CancellationToken cancellationToken)
    {
        if (source.ConnectionId is { } connectionId)
        {
            return (connections.Find(workspaceId, connectionId, cancellationToken)
                ?? throw new WorkspaceWorktreeException("This provider connection is unavailable in the selected workspace."), source.Locator!);
        }

        HostedRepositoryAddress parsed = hosted.ParseAddress(source.Address!);
        return (connections.Register(workspaceId, parsed.Provider, parsed.ServiceUrl, cancellationToken)
            ?? throw new WorkspaceWorktreeException("This workspace is not available on this Epic host."), parsed.Locator);
    }

    private static bool SameOrigin(RepositoryRemote? left, RepositoryRemote? right) =>
        left?.CloneUrl == right?.CloneUrl && left?.HostedTarget == right?.HostedTarget;

    private static HostedRepositoryTarget? PinnedTarget(GitRepository repository) =>
        repository.Remotes.FirstOrDefault(remote => remote.HostedTarget?.Identity is not null && remote.HttpsCloneUrl is not null)?.HostedTarget;

    private WorkspaceProviderConnection RequireConnection(Guid workspaceId, HostedRepositoryTarget source, CancellationToken token) =>
        connections.Find(workspaceId, source.ConnectionId, token) ?? throw UnverifiedOrigin();

    private static void VerifyIdentity(HostedRepositoryTarget source, ProviderRepositoryDto resolved)
    {
        if (source.Identity?.HasSameNativeId(resolved.Provider, resolved.NativeRepositoryId) != true)
        {
            throw UnverifiedOrigin();
        }
    }

    private static WorkspaceWorktreeException UnverifiedOrigin() =>
        new("The checkout source could not be verified against the retained repository identity.");
}

/// <summary>
/// Asks to clone one provider repository into the workspace folder and to track it under a checkout name.
/// </summary>
/// <param name="WorkspaceId">The workspace that will hold the checkout.</param>
/// <param name="Source">Where the repository is found at its provider.</param>
/// <param name="CheckoutName">The folder name of the clone: one portable directory name without a leading period.</param>
/// <param name="ShortKey">A compact label for the repository, or null or blank for none.</param>
public sealed record LinkRepository(Guid WorkspaceId, RepositorySource Source, string CheckoutName, string? ShortKey);

/// <summary>
/// Names a provider repository in one of the two ways a caller can: chosen from a connection's list, or typed as an address.
/// </summary>
/// <remarks>Exactly one way is set. Create it through <see cref="Parse"/>, which admits the caller's flat input.</remarks>
public sealed record RepositorySource
{
    private RepositorySource(Guid? connectionId, string? locator, Uri? address)
    {
        ConnectionId = connectionId;
        Locator = locator;
        Address = address;
    }

    /// <summary>
    /// The provider connection the repository was chosen from, or null when the caller typed an address.
    /// </summary>
    public Guid? ConnectionId { get; }

    /// <summary>
    /// The repository as the connection's list names it. Set together with <see cref="ConnectionId"/>.
    /// </summary>
    public string? Locator { get; }

    /// <summary>
    /// The absolute address the caller typed, or null when the repository was chosen from a connection.
    /// </summary>
    /// <remarks>Whether a supported provider serves the address is decided when the link resolves it.</remarks>
    public Uri? Address { get; }

    /// <summary>
    /// Admits the flat input of a link request as one source.
    /// </summary>
    /// <param name="connectionId">The connection of a listed repository. Give it with <paramref name="locator"/> and without <paramref name="url"/>.</param>
    /// <param name="locator">The listed repository's locator, kept exactly as given.</param>
    /// <param name="url">An absolute repository address. Give it without a connection and without a locator.</param>
    /// <returns>The source by connection and locator, or by address.</returns>
    /// <exception cref="WorkspaceWorktreeException">
    /// Both ways or neither are given, a listed repository lacks its connection or locator, or the address is not absolute.
    /// </exception>
    public static RepositorySource Parse(Guid? connectionId, string? locator, string? url)
    {
        if (connectionId is { } id && !string.IsNullOrWhiteSpace(locator) && string.IsNullOrWhiteSpace(url))
        {
            return new(id, locator, null);
        }

        if (connectionId is null && string.IsNullOrWhiteSpace(locator) && Uri.TryCreate(url, UriKind.Absolute, out Uri? address))
        {
            return new(null, null, address);
        }

        throw new WorkspaceWorktreeException("Choose one provider repository or enter its HTTPS repository URL.");
    }
}
