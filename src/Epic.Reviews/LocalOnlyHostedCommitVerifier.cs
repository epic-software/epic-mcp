using Epic.Workspace.Contracts;

namespace Epic.Reviews;

/// <summary>
/// Supplies a local-only verification policy for hosts that deliberately omit hosted providers.
/// </summary>
public sealed class LocalOnlyHostedCommitVerifier : IWorkspaceHostedCommitVerifier
{
    private LocalOnlyHostedCommitVerifier()
    {
    }

    /// <summary>
    /// Shares the stateless local-only policy across callers.
    /// </summary>
    public static LocalOnlyHostedCommitVerifier Instance { get; } = new();

    /// <summary>
    /// Reports an unavailable hosted source without reading the checkout or contacting a provider.
    /// </summary>
    /// <inheritdoc />
    public Task<HostedCommitVerification> VerifyAsync(Guid workspaceId, Guid repositoryId, string commit, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!GitObjectId.IsFull(commit))
        {
            // Registration passes the commit of an admitted source, so a malformed one is a defect of the calling code.
            throw new ArgumentOutOfRangeException(nameof(commit), "Supply the full Git commit SHA under review.");
        }

        return Task.FromResult(HostedCommitVerification.Unavailable);
    }
}
