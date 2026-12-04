namespace Epic.Workspace.Contracts;

/// <summary>
/// Checks one commit through the provider connection that scopes its repository ID.
/// </summary>
public interface IWorkspaceHostedCommitReader
{
    /// <summary>
    /// Returns the canonical service address, with a trailing slash so it scopes repository routes.
    /// </summary>
    /// <inheritdoc cref="IWorkspaceHostedRepositories.NormalizeServiceUrl" />
    Uri NormalizeServiceUrl(string provider, Uri serviceUrl);

    /// <summary>
    /// Looks for the full commit ID in the selected repository.
    /// </summary>
    /// <remarks>The <paramref name="nativeRepositoryId"/> must be resolved within the selected connection.</remarks>
    /// <returns>A confirmed match, or null when the provider reports the commit absent or hidden.</returns>
    /// <exception cref="WorkspaceProviderException">The request failed or the response did not confirm the requested commit.</exception>
    /// <exception cref="ArgumentNullException">The commit object ID is null.</exception>
    /// <exception cref="OperationCanceledException">The supplied token was canceled.</exception>
    Task<HostedCommitMatch?> VerifyCommitAsync(WorkspaceProviderConnection connection, string nativeRepositoryId, GitObjectId commit,
        CancellationToken cancellationToken);
}

/// <summary>
/// Confirms the requested commit even when the response has no usable browser URL.
/// </summary>
/// <param name="SuggestedUrl">A provider-supplied URL that Workspace must validate before retention.</param>
public sealed record HostedCommitMatch(Uri? SuggestedUrl);
