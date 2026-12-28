namespace Epic.Workspace.Contracts;

/// <summary>
/// Reads verified activity links through the workspace's retained provider connection.
/// </summary>
public interface IRepositoryActivityLinks
{
    /// <summary>
    /// Revalidates the hosted repository identity through the same provider policy as the activity lookup.
    /// </summary>
    Task<HostedRemoteIdentity?> ResolveOriginAsync(WorkspaceProviderConnection connection, string origin, CancellationToken cancellationToken);

    /// <summary>
    /// Resolves links for the given commit IDs after Workspace has verified their checkout's hosted repository.
    /// </summary>
    Task<RepositoryActivityLinksRead> ResolveAsync(WorkspaceProviderConnection connection,
        HostedRemoteIdentity repository, string branch, IReadOnlyList<GitObjectId> commits, CancellationToken cancellationToken);
}

/// <summary>
/// Keeps confirmed links available when part of an optional provider read fails or reaches its limit.
/// </summary>
/// <param name="Links">Verified browser links keyed by full commit ID.</param>
/// <param name="Incomplete">Whether the provider could not complete checks for the displayed history.</param>
/// <param name="LocalOnly">Whether the checkout has no registered hosted repository to ask.</param>
public sealed record RepositoryActivityLinksRead(IReadOnlyDictionary<string, RepositoryActivityLink> Links, bool Incomplete, bool LocalOnly = false);

/// <summary>
/// Supplies browser destinations for one commit and, where identifiable, its merge pull request.
/// </summary>
/// <param name="CommitUrl">The commit in its hosted repository.</param>
/// <param name="PullRequestNumber">The number of the identified merge pull request, when available.</param>
/// <param name="PullRequestUrl">The pull request in the same repository, when available.</param>
public sealed record RepositoryActivityLink(Uri CommitUrl, int? PullRequestNumber, Uri? PullRequestUrl);
