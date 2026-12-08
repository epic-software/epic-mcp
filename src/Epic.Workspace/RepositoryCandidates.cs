using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Lists repository candidates within a workspace's provider grants and excludes already assigned repositories.
/// </summary>
public sealed class RepositoryCandidates(IWorkspaceCheckoutStore store, IWorkspaceProviderConnections connections,
    IWorkspaceHostedRepositories hosted)
{
    /// <summary>
    /// Lists candidates from every connection with independent failures.
    /// </summary>
    public async Task<RepositoryCandidateList> ListAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        WorkspaceCheckouts current = store.Read(checkouts => RepositorySelection.Require(checkouts, workspaceId), cancellationToken);
        WorkspaceProviderConnection[] endpoints = connections.List(workspaceId, cancellationToken);
        (RepositoryCandidate[] Candidates, RepositoryCandidateError? Error)[] results = await Task.WhenAll(endpoints.Select(connection => ReadAsync(connection, current, cancellationToken)));
        return new([.. results.SelectMany(result => result.Candidates).OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase)],
            [.. results.Select(result => result.Error).OfType<RepositoryCandidateError>()]);
    }

    private async Task<(RepositoryCandidate[] Candidates, RepositoryCandidateError? Error)> ReadAsync(WorkspaceProviderConnection connection,
        WorkspaceCheckouts current, CancellationToken cancellationToken)
    {
        try
        {
            ResolvedHostedRepository[] repositories = await hosted.ListAsync(connection, cancellationToken);
            return ([.. repositories.Where(candidate => !current.Repositories.Any(repository => Matches(repository, connection.Id, candidate)))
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
    /// <param name="repository">A repository assigned to the workspace.</param>
    /// <param name="connectionId">The connection that listed the candidate.</param>
    /// <param name="candidate">The provider repository listed through that connection.</param>
    /// <returns>
    /// True when a hosted remote of the repository is pinned through the connection to the same provider and
    /// native identity, or when no hosted remote has an identity and the HTTPS address of the primary remote
    /// equals the candidate's clone address.
    /// </returns>
    internal static bool Matches(GitRepository repository, Guid connectionId, ResolvedHostedRepository candidate)
    {
        HostedRepositoryTarget[] targets = [.. repository.Remotes.Select(remote => remote.HostedTarget).OfType<HostedRepositoryTarget>()];
        return targets.Any(target => target.ConnectionId == connectionId
            && target.Identity is { } identity && identity.HasSameNativeId(candidate.Identity.Provider, candidate.Identity.NativeRepositoryId))
            || targets.All(target => target.Identity is null) && repository.PrimaryRemote?.HttpsCloneUrl == candidate.CloneUrl;
    }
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
