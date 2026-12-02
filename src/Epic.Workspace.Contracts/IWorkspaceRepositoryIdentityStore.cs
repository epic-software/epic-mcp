namespace Epic.Workspace.Contracts;

/// <summary>Retains the verified identity of a local checkout without changing an existing hosted registration.</summary>
public interface IWorkspaceRepositoryIdentityStore
{
    /// <summary>
    /// Pins the identity to the workspace checkout, or accepts the same identity already pinned by another caller.
    /// Returns false when the checkout is unavailable or has a different hosted registration.
    /// </summary>
    bool TryPin(Guid workspaceId, Guid repositoryId, ProviderRepositoryDto identity, Uri repositoryUrl, CancellationToken cancellationToken);
}
