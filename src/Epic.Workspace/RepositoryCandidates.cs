using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Lists repository candidates within a workspace's provider grants and excludes already assigned repositories.
/// </summary>
public sealed class RepositoryCandidates(IWorkspaceCheckoutStore store, IWorkspaceProviderConnections connections,
    IWorkspaceHostedRepositoryDiscovery hosted)
{
    /// <summary>
    /// Lists candidates from every connection with independent failures.
    /// </summary>
    public async Task<RepositoryCandidateList> ListAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        _ = store.Read(checkouts => RepositorySelection.Require(checkouts, workspaceId), cancellationToken);
        WorkspaceProviderConnection[] endpoints = connections.List(workspaceId, cancellationToken);
        (RepositoryCandidate[] Candidates, RepositoryCandidateError? Error)[] results = await Task.WhenAll(endpoints.Select(connection => ReadAsync(connection, cancellationToken)));
        return new([.. results.SelectMany(result => result.Candidates).OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase)],
            [.. results.Select(result => result.Error).OfType<RepositoryCandidateError>()]);
    }

    private async Task<(RepositoryCandidate[] Candidates, RepositoryCandidateError? Error)> ReadAsync(WorkspaceProviderConnection connection,
        CancellationToken cancellationToken)
    {
        try
        {
            ResolvedHostedRepository[] repositories = await hosted.ListAsync(connection, cancellationToken);
            return (store.Read(reader =>
            {
                if (reader.FindConnection(connection.WorkspaceId, connection.Id) is not { } retained)
                {
                    return [];
                }

                return repositories.Where(candidate =>
                {
                    GitRepository repository = RepositoryTracking.HostedCandidate(retained, candidate);
                    return RepositoryRelink.CanAssignOrigin(connection.WorkspaceId, repository, reader.SharingRemote(repository));
                }).Select(candidate => new RepositoryCandidate(connection.Id, candidate.Locator, candidate.Name, connection.Provider,
                    candidate.Identity.Organization, RepositoryLinking.LinkSubject(connection.Id, candidate.Identity.NativeRepositoryId))).ToArray();
            }, cancellationToken), null);
        }
        catch (WorkspaceProviderException error)
        {
            return ([], new(connection.Id, error.Message));
        }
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
/// <param name="SourceKey">The stable provider identity scoped to the connection, shared with Link operations.</param>
public sealed record RepositoryCandidate(Guid ConnectionId, string Locator, string Name, string Provider, string Owner, string SourceKey);

/// <summary>
/// Explains why one connection could not list repositories.
/// </summary>
/// <param name="ConnectionId">Workspace connection whose listing failed.</param>
/// <param name="Message">Reason the connection could not answer.</param>
public sealed record RepositoryCandidateError(Guid ConnectionId, string Message);
