namespace Epic.Workspace.Contracts;

/// <summary>
/// Reads hosted repositories through a provider connection of a workspace, without using a checkout.
/// </summary>
/// <remarks>
/// A connection is sent a host credential only when the operator approved its endpoint for its workspace.
/// Every other read is anonymous. Each failure is a <see cref="WorkspaceProviderException"/> whose
/// <see cref="WorkspaceProviderException.Failure"/> tells a caller's mistake from hidden content and from
/// a provider that could not answer.
/// </remarks>
public interface IWorkspaceHostedRepositories
{
    /// <summary>
    /// Admits a provider endpoint and returns the address to register for it.
    /// </summary>
    /// <param name="provider">The provider of the connection, <c>GitHub</c> or <c>AzureDevOps</c>.</param>
    /// <param name="serviceUrl">The address the caller wrote.</param>
    /// <returns>The canonical address. It never keeps a host the caller wrote.</returns>
    /// <exception cref="WorkspaceProviderException">The provider or the address is not supported.</exception>
    Uri NormalizeServiceUrl(string provider, Uri serviceUrl);

    /// <summary>
    /// Identifies the endpoint and provider locator of a supported repository HTTPS address.
    /// </summary>
    /// <exception cref="WorkspaceProviderException">The address does not name a supported HTTPS repository.</exception>
    HostedRepositoryAddress ParseAddress(Uri address);

    /// <summary>
    /// Lists repositories that the selected connection can discover without reading any checkout.
    /// </summary>
    /// <exception cref="WorkspaceProviderException">The connection cannot enumerate repositories or returned an incomplete list.</exception>
    Task<ResolvedHostedRepository[]> ListAsync(WorkspaceProviderConnection connection, CancellationToken cancellationToken);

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

    /// <summary>
    /// Reads the commit at the head of a fully qualified branch.
    /// </summary>
    /// <param name="connection">The provider connection to read through.</param>
    /// <param name="repository">A repository resolved through that connection.</param>
    /// <param name="refName">The branch, such as <c>refs/heads/main</c>.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The full ID of the head commit, in lowercase.</returns>
    Task<string> ReadHeadAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string refName,
        CancellationToken cancellationToken);

    /// <summary>
    /// Reads regular files at one pinned commit, with the commit that last changed each of them.
    /// </summary>
    /// <param name="connection">The provider connection to read through.</param>
    /// <param name="repository">A repository resolved through that connection.</param>
    /// <param name="commit">The full ID of the pinned commit.</param>
    /// <param name="files">The files to read, each once.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>One file per request, in the order of the requests.</returns>
    /// <remarks>What the files of one call share, such as the commit and a directory, is read once.</remarks>
    Task<HostedFile[]> ReadFilesAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string commit,
        HostedFileRequest[] files, CancellationToken cancellationToken);
}

/// <summary>
/// Routes an admitted hosted repository URL to the provider that must verify its identity.
/// </summary>
/// <param name="Provider">The Workspace provider name of the URL.</param>
/// <param name="ServiceUrl">The canonical endpoint to register in the workspace.</param>
/// <param name="Locator">The repository locator to resolve through that endpoint.</param>
public sealed record HostedRepositoryAddress(string Provider, Uri ServiceUrl, string Locator);

/// <summary>
/// Holds verified provider data that can be compared across display-name and locator changes.
/// </summary>
/// <param name="Identity">The provider's stable identity of the repository.</param>
/// <param name="Locator">The provider's current address of the repository.</param>
/// <param name="Name">The current name of the repository.</param>
/// <param name="CloneUrl">The address Git clones from.</param>
public sealed record ResolvedHostedRepository(ProviderRepositoryDto Identity, string Locator, string Name, Uri CloneUrl);

/// <summary>
/// Selects one file of a hosted repository and bounds its size.
/// </summary>
/// <param name="Path">The forward-slash path of the file in the repository.</param>
/// <param name="SizeLimit">The largest file accepted, in bytes.</param>
public sealed record HostedFileRequest(string Path, int SizeLimit);

/// <summary>
/// Supplies the exact bytes of a file at a commit and the commit that last changed it.
/// </summary>
/// <param name="Path">The path that was requested.</param>
/// <param name="Content">The bytes of the Git blob.</param>
/// <param name="LastChangedCommit">The full ID of the last commit, at or before the pinned one, that changed the file.</param>
public sealed record HostedFile(string Path, byte[] Content, string LastChangedCommit);
