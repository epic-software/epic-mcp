using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace;

namespace Epic.Infra.Git;

/// <summary>
/// Reads only the registered checkout's origin and keeps Git off the host's stdio transport.
/// </summary>
public sealed class GitOriginQueryService : IGitOriginQueryService, IWorkspaceCheckoutOriginReader
{
    async Task<string?> IWorkspaceCheckoutOriginReader.ReadAsync(string checkoutPath, CancellationToken cancellationToken)
    {
        try
        {
            return await GetOriginAsync(checkoutPath, cancellationToken).ConfigureAwait(false);
        }
        catch (PullRequestAccessException)
        {
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<string> GetOriginAsync(string? checkoutPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(checkoutPath))
        {
            throw new PullRequestAccessException("This repository has no registered checkout.");
        }

        return await GitDiffCommand.ReadOriginAsync(checkoutPath, cancellationToken).ConfigureAwait(false);
    }
}
