using System.Globalization;
using Epic.Workspace.Contracts;

namespace Epic.Workspace.Data.Providers;

/// <summary>
/// Builds activity destinations from verified commits in the repository Workspace admitted.
/// </summary>
internal sealed class RepositoryActivityLinks(HostedRepositoryReader hosted, TimeProvider clock) : IRepositoryActivityLinks
{
    private static readonly TimeSpan s_readWindow = TimeSpan.FromSeconds(12);

    /// <inheritdoc />
    public Task<HostedRemoteIdentity?> ResolveOriginAsync(WorkspaceProviderConnection connection, string origin,
        CancellationToken cancellationToken) => hosted.ResolveActivityOriginAsync(connection, origin, cancellationToken);

    /// <inheritdoc />
    public async Task<RepositoryActivityLinksRead> ResolveAsync(WorkspaceProviderConnection connection,
        HostedRemoteIdentity repository, string branch, IReadOnlyList<GitObjectId> commits, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Uri endpoint = HostedRepositoryReader.NormalizeEndpoint(connection.Provider, connection.ServiceUrl);
        if (commits.Count == 0 || repository.BrowserAddress is not { } browser
            || HostedRepositoryReader.NormalizeEndpoint(connection.Provider, browser.ServiceUrl) != endpoint
            || !HostedServiceAddress.Contains(endpoint, browser.RepositoryUrl))
        {
            return new(new Dictionary<string, RepositoryActivityLink>(), Incomplete: commits.Count != 0);
        }

        connection = connection with { ServiceUrl = endpoint };
        GitObjectId[] ids = commits.Distinct().ToArray();
        var activity = new HostedGitActivity();
        using var deadline = new CancellationTokenSource(s_readWindow, clock);
        using var bounded = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token, cancellationToken);
        try
        {
            await hosted.ReadActivityAsync(connection, repository, branch, ids, activity, bounded.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            activity.MarkIncomplete();
        }
        catch (WorkspaceProviderException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            activity.MarkIncomplete();
        }

        cancellationToken.ThrowIfCancellationRequested();
        var page = new Uri(browser.RepositoryUrl.AbsoluteUri.TrimEnd('/') + "/");
        string pullPath = connection.Provider == "GitHub" ? "pull" : "pullrequest";
        var links = activity.Commits.ToDictionary(commit => commit.Key, commit =>
        {
            var commitUrl = new Uri(page, "commit/" + commit.Key);
            return commit.Value is { } pull
                ? new RepositoryActivityLink(commitUrl, pull, new Uri(page, string.Create(CultureInfo.InvariantCulture, $"{pullPath}/{pull}")))
                : new RepositoryActivityLink(commitUrl, null, null);
        }, StringComparer.Ordinal);
        return new(links, activity.Incomplete);
    }
}
