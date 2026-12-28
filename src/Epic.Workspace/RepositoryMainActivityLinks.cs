using System.Collections.Frozen;
using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Enriches a local history snapshot only through its registered hosted repository.
/// </summary>
public sealed class RepositoryMainActivityLinks(IWorkspaceHostedCheckoutReader remotes, IWorkspaceCheckoutOriginReader origins,
    IRepositoryHistoryReader reader, IWorkspaceProviderConnectionReader connections, IRepositoryActivityLinks links, TimeProvider clock)
{
    private static readonly RepositoryActivityLinksRead s_localOnly = new(FrozenDictionary<string, RepositoryActivityLink>.Empty, Incomplete: false, LocalOnly: true);
    private static readonly RepositoryActivityLinksRead s_incomplete = new(FrozenDictionary<string, RepositoryActivityLink>.Empty, Incomplete: true);

    /// <summary>
    /// Reads links for the displayed history only while its checkout and hosted binding still match.
    /// </summary>
    /// <remarks>
    /// This read runs separately from local history. A provider or storage failure can be reported by the caller
    /// without holding or replacing the commit rows.
    /// </remarks>
    public async Task<RepositoryActivityLinksRead> ReadAsync(Guid workspaceId, Guid repositoryId, string baseRef,
        string headCommit, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!GitObjectId.TryParse(headCommit, out GitObjectId? requestedHead))
        {
            throw new RepositoryChangesException("Supply the full SHA from the displayed Main activity history.");
        }

        HostedCheckoutSnapshot? checkout = remotes.ReadCheckout(workspaceId, repositoryId, cancellationToken);
        if (checkout is null)
        {
            return s_incomplete;
        }

        if (checkout.HostedRepositories.Count == 0)
        {
            return s_localOnly;
        }

        if (HostedCheckoutOrigin.VerifiedPin(checkout) is not { } pin)
        {
            return s_incomplete;
        }

        RepositoryBranchHistory history = await reader.MainActivityAsync(checkout.Path, cancellationToken).ConfigureAwait(false);
        if (history.BaseRef != baseRef || history.Branch is not { } branch
            || history.Commits is not [var head, ..]
            || !string.Equals(head.Sha, requestedHead.Value, StringComparison.OrdinalIgnoreCase))
        {
            return s_incomplete;
        }

        WorkspaceProviderConnection? connection = connections.Find(workspaceId, pin.ConnectionId, cancellationToken);
        if (connection is null || connection.Id != pin.ConnectionId || connection.WorkspaceId != workspaceId)
        {
            return s_incomplete;
        }

        var commits = new List<GitObjectId>(history.Commits.Length);
        foreach (RepositoryCommit commit in history.Commits)
        {
            if (GitObjectId.TryParse(commit.Sha, out GitObjectId? objectId))
            {
                commits.Add(objectId);
            }
        }

        // Bound each validation stage separately so slow admission cannot consume the provider's
        // partial-result window or the time reserved to recheck the checkout.
        (string Origin, HostedRemoteIdentity Repository)? admitted =
            await AdmitOriginAsync(connection, checkout, pin.Identity, cancellationToken).ConfigureAwait(false);
        if (admitted is not { } verified)
        {
            return s_incomplete;
        }

        RepositoryActivityLinksRead result =
            await links.ResolveAsync(connection, verified.Repository, branch, commits, cancellationToken).ConfigureAwait(false);
        return await IsCurrentAsync(workspaceId, repositoryId, checkout, verified.Origin, cancellationToken).ConfigureAwait(false)
            ? result
            : s_incomplete;
    }

    private async Task<(string Origin, HostedRemoteIdentity Repository)?> AdmitOriginAsync(WorkspaceProviderConnection connection,
        HostedCheckoutSnapshot checkout, RepositoryIdentity expected, CancellationToken cancellationToken)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20), clock);
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token, cancellationToken);
        try
        {
            string? origin = await origins.ReadAsync(checkout.Path, bounded.Token).ConfigureAwait(false);
            if (origin is null)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return null;
            }

            HostedRemoteIdentity? observed = await links.ResolveOriginAsync(connection, origin, bounded.Token).ConfigureAwait(false);
            bounded.Token.ThrowIfCancellationRequested();
            return observed is not null && expected.HasSameNativeId(observed.Identity.Provider, observed.Identity.NativeRepositoryId)
                ? (origin, observed)
                : null;
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    private async Task<bool> IsCurrentAsync(Guid workspaceId, Guid repositoryId, HostedCheckoutSnapshot checkout, string origin,
        CancellationToken cancellationToken)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10), clock);
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token, cancellationToken);
        try
        {
            return await HostedCheckoutOrigin.IsCurrentAsync(remotes, origins, workspaceId, repositoryId, checkout, origin, bounded.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }
}
