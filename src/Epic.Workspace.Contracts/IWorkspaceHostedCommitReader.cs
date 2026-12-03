namespace Epic.Workspace.Contracts;

/// <summary>
/// Checks one commit through the provider connection that scopes its repository ID.
/// </summary>
public interface IWorkspaceHostedCommitReader
{
    /// <summary>
    /// Completes only when the provider confirms the full commit ID in the selected repository.
    /// </summary>
    /// <returns>The canonical service endpoint used to verify the commit.</returns>
    /// <exception cref="WorkspaceProviderException">The provider did not confirm the requested commit.</exception>
    /// <exception cref="ArgumentException">The commit is not a full Git object ID.</exception>
    Task<Uri> VerifyCommitAsync(WorkspaceProviderConnection connection, string nativeRepositoryId, string commit, CancellationToken cancellationToken);
}
