using Epic.Workspace.Contracts;

namespace Epic.Workspace;

/// <summary>
/// Lists repository candidates within a workspace's provider grants and excludes already assigned repositories.
/// </summary>
public sealed class RepositoryCandidates(IRepositoryLinkStorage storage, IWorkspaceProviderConnections connections,
    IWorkspaceHostedRepositories hosted)
{
    /// <summary>
    /// Lists candidates from every connection with independent failures.
    /// </summary>
    public async Task<RepositoryCandidateList> ListAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        RepositoryLinkSnapshot snapshot = RepositorySelection.Read(storage, workspaceId, cancellationToken);
        WorkspaceProviderConnection[] endpoints = connections.List(workspaceId, cancellationToken);
        (RepositoryCandidate[] Candidates, RepositoryCandidateError? Error)[] results = await Task.WhenAll(endpoints.Select(connection => ReadAsync(connection, snapshot, cancellationToken)));
        return new([.. results.SelectMany(result => result.Candidates).OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase)],
            [.. results.Select(result => result.Error).OfType<RepositoryCandidateError>()]);
    }

    private async Task<(RepositoryCandidate[] Candidates, RepositoryCandidateError? Error)> ReadAsync(WorkspaceProviderConnection connection,
        RepositoryLinkSnapshot snapshot, CancellationToken cancellationToken)
    {
        try
        {
            ResolvedHostedRepository[] repositories = await hosted.ListAsync(connection, cancellationToken);
            return ([.. repositories.Where(candidate => !snapshot.Checkouts.Any(checkout => Matches(checkout, connection.Id, candidate)))
                .Select(candidate => new RepositoryCandidate(connection.Id, candidate.Locator, candidate.Name, connection.Provider,
                    candidate.Identity.Organization))], null);
        }
        catch (WorkspaceProviderException error)
        {
            return ([], new(connection.Id, error.Message));
        }
    }

    /// <summary>
    /// Uses the stable identity within its connection, or the exact remote address if no identity was retained.
    /// </summary>
    internal static bool Matches(ManagedRepositoryCheckout checkout, Guid connectionId, ResolvedHostedRepository candidate) =>
        checkout.HostedRepositories.Any(remote => remote.ConnectionId == connectionId
            && remote.Identity is { } identity && identity.Provider == candidate.Identity.Provider
            && identity.NativeRepositoryId == candidate.Identity.NativeRepositoryId)
        || checkout.HostedRepositories.All(remote => remote.Identity is null) && checkout.KnownCloneUrl == candidate.CloneUrl;
}

/// <summary>
/// Reports untracked provider repositories and failed connections.
/// </summary>
/// <param name="Repositories">Candidates visible under the workspace's grants.</param>
/// <param name="Errors">Connections whose listing failed.</param>
public sealed record RepositoryCandidateList(RepositoryCandidate[] Repositories, RepositoryCandidateError[] Errors);

/// <summary>
/// Identifies one hosted repository available for linking.
/// </summary>
/// <param name="ConnectionId">Workspace connection that listed the repository.</param>
/// <param name="Locator">Current provider locator supplied back when linking.</param>
/// <param name="Name">Display name at the provider.</param>
/// <param name="Provider">Provider of the connection.</param>
/// <param name="Owner">Provider organization or owner address.</param>
public sealed record RepositoryCandidate(Guid ConnectionId, string Locator, string Name, string Provider, string Owner);

/// <summary>
/// Explains why one connection could not list repositories.
/// </summary>
/// <param name="ConnectionId">Workspace connection whose listing failed.</param>
/// <param name="Message">Reason the connection could not answer.</param>
public sealed record RepositoryCandidateError(Guid ConnectionId, string Message);
