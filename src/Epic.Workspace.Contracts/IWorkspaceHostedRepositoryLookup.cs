namespace Epic.Workspace.Contracts;

/// <summary>Resolves provider identity and verifies code access for Link and hosted source reads.</summary>
public interface IWorkspaceHostedRepositoryLookup
{
    /// <summary>
    /// Resolves a locator to the repository's stable identity and checks that its code can be read.
    /// </summary>
    /// <param name="connection">The provider connection to read through.</param>
    /// <param name="locator">The provider's own address of the repository, such as <c>owner/repository</c>.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    Task<ResolvedHostedRepository> ResolveAsync(WorkspaceProviderConnection connection, string locator, CancellationToken cancellationToken);

    /// <summary>
    /// Resolves a repository by the provider's stable ID and checks that its code can still be read.
    /// </summary>
    /// <param name="connection">The provider connection to read through.</param>
    /// <param name="nativeRepositoryId">The provider's own stable ID of the repository.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The repository with its current labels and locator.</returns>
    Task<ResolvedHostedRepository> ResolveByIdAsync(WorkspaceProviderConnection connection, string nativeRepositoryId,
        CancellationToken cancellationToken);
}
