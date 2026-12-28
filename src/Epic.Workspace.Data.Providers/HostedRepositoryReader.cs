using Epic.Connectors.Ado;
using Epic.Connectors.GitHub;
using Epic.Workspace.Contracts;

namespace Epic.Workspace.Data.Providers;

/// <summary>
/// Resolves hosted repositories by their stable identity and reads their files at a pinned commit, on
/// GitHub and on Azure DevOps Services.
/// </summary>
internal sealed class HostedRepositoryReader(Func<HostedProviderHttp> gitHub, Func<HostedProviderHttp> ado)
    : IWorkspaceHostedRepositories, IWorkspaceHostedRepositoryDiscovery, IWorkspaceHostedRepositoryResolver, IWorkspaceHostedCommitReader
{
    private readonly Lazy<GitHubHostedGitProvider> _gitHub = new(() => new GitHubHostedGitProvider(gitHub()), LazyThreadSafetyMode.PublicationOnly);
    private readonly Lazy<IHostedGitProvider> _ado = new(() => new AdoHostedGitProvider(ado()), LazyThreadSafetyMode.PublicationOnly);

    /// <inheritdoc cref="IWorkspaceHostedRepositories.NormalizeServiceUrl" />
    public Uri NormalizeServiceUrl(string provider, Uri serviceUrl) => NormalizeEndpoint(provider, serviceUrl);

    /// <summary>
    /// Routes a supported HTTPS repository address without contacting a provider or reading a credential.
    /// </summary>
    public HostedRepositoryAddress ParseAddress(Uri address)
    {
        if (address is not null && address.IsAbsoluteUri && address.Scheme == Uri.UriSchemeHttps && address.IsDefaultPort
            && address.UserInfo.Length == 0 && address.Query.Length == 0 && address.Fragment.Length == 0
            && !address.OriginalString.Any(char.IsControl))
        {
            if (GitHubRepositoryAddress.TryParse(address.OriginalString, out GitHubRepositoryAddress? gitHub))
            {
                return new HostedRepositoryAddress("GitHub", new Uri("https://github.com/"), $"{gitHub.Owner}/{gitHub.Repository}");
            }

            if (AdoRepositoryAddress.TryParse(address.OriginalString, out AdoRepositoryAddress? ado)
                && AdoHostedGitProvider.ValidSegment(ado.Project) && AdoHostedGitProvider.ValidSegment(ado.Repository))
            {
                return new HostedRepositoryAddress("AzureDevOps", NormalizeEndpoint("AzureDevOps", ado.OrganizationUrl), $"{ado.Project}/{ado.Repository}");
            }
        }

        throw WorkspaceProviderException.Invalid("Enter the HTTPS URL of a GitHub or Azure DevOps Services repository without credentials, a query, or a fragment.");
    }

    /// <summary>
    /// Lists repositories through the selected workspace connection after normalizing its endpoint.
    /// </summary>
    public Task<ResolvedHostedRepository[]> ListAsync(WorkspaceProviderConnection connection, CancellationToken cancellationToken)
    {
        connection = Normalize(connection);
        return Provider(connection).ListAsync(connection, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<ResolvedHostedRepository> ResolveAsync(WorkspaceProviderConnection connection, string locator,
        CancellationToken cancellationToken)
    {
        connection = Normalize(connection);
        IHostedGitProvider provider = Provider(connection);
        ResolvedHostedRepository repository = await provider.FindAsync(connection, locator, cancellationToken).ConfigureAwait(false);
        await provider.VerifyReadAsync(connection, repository, cancellationToken).ConfigureAwait(false);
        return repository;
    }

    /// <inheritdoc />
    public async Task<ResolvedHostedRepository> ResolveByIdAsync(WorkspaceProviderConnection connection, string nativeRepositoryId,
        CancellationToken cancellationToken)
    {
        connection = Normalize(connection);
        IHostedGitProvider provider = Provider(connection);
        ResolvedHostedRepository repository = await provider.FindByIdAsync(connection, nativeRepositoryId, cancellationToken).ConfigureAwait(false);
        if (repository.Identity.NativeRepositoryId != nativeRepositoryId)
        {
            throw WorkspaceProviderException.InvalidMetadata("The provider returned a different repository.");
        }

        await provider.VerifyReadAsync(connection, repository, cancellationToken).ConfigureAwait(false);
        return repository;
    }

    /// <summary>
    /// Resolves an origin's hosted repository identity from metadata before any code or commit read.
    /// </summary>
    /// <inheritdoc />
    public Task<HostedRemoteIdentity?> ResolveOriginAsync(WorkspaceProviderConnection connection, string origin,
        CancellationToken cancellationToken) => ResolveOriginAsync(connection, origin, forActivity: false, cancellationToken);

    /// <summary>
    /// Revalidates a checkout origin under the same request allowance as Main activity.
    /// </summary>
    internal Task<HostedRemoteIdentity?> ResolveActivityOriginAsync(WorkspaceProviderConnection connection, string origin,
        CancellationToken cancellationToken) => ResolveOriginAsync(connection, origin, forActivity: true, cancellationToken);

    private async Task<HostedRemoteIdentity?> ResolveOriginAsync(WorkspaceProviderConnection connection, string origin, bool forActivity,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        connection = Normalize(connection);
        string? locator = connection.Provider switch
        {
            "GitHub" when GitHubRepositoryAddress.TryParse(origin, out GitHubRepositoryAddress? gitHub) => $"{gitHub.Owner}/{gitHub.Repository}",
            "AzureDevOps" when AdoRepositoryAddress.TryParse(origin, out AdoRepositoryAddress? ado)
                && AdoRepositoryAddress.NormalizeOrganizationEndpoint(ado.OrganizationUrl) == connection.ServiceUrl => $"{ado.Project}/{ado.Repository}",
            _ => null
        };
        if (locator is null)
        {
            return null;
        }

        try
        {
            // A confirmed identity mismatch must survive a later failure to read code.
            IHostedGitProvider provider = Provider(connection);
            ResolvedHostedRepository repository = forActivity && provider is GitHubHostedGitProvider gitHub
                ? await gitHub.FindActivityRepositoryAsync(connection, locator, cancellationToken).ConfigureAwait(false)
                : await provider.FindAsync(connection, locator, cancellationToken).ConfigureAwait(false);
            return new HostedRemoteIdentity(repository.Identity, repository.Locator, repository.CloneUrl)
            {
                BrowserAddress = provider.BrowserAddress(connection, repository)
            };
        }
        catch (WorkspaceProviderException error) when (error.Failure is WorkspaceProviderFailure.NotFound or WorkspaceProviderFailure.InvalidRequest)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }
    }

    /// <summary>
    /// Confirms the requested full commit through the selected provider connection and native repository ID.
    /// </summary>
    /// <inheritdoc />
    public Task<HostedCommitMatch?> VerifyCommitAsync(WorkspaceProviderConnection connection, string nativeRepositoryId, GitObjectId commit,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(commit);
        connection = Normalize(connection);
        return Provider(connection).VerifyCommitAsync(connection, nativeRepositoryId, commit.Value, cancellationToken);
    }

    /// <summary>
    /// Asks the admitted provider for activity using the repository identity Workspace already verified.
    /// </summary>
    internal Task ReadActivityAsync(WorkspaceProviderConnection connection, HostedRemoteIdentity repository, string branch,
        IReadOnlyList<GitObjectId> commits, HostedGitActivity activity, CancellationToken cancellationToken)
    {
        connection = Normalize(connection);
        return Provider(connection).ReadActivityAsync(connection, repository, branch, commits, activity, cancellationToken);
    }

    /// <inheritdoc />
    public Task<string> ReadHeadAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string refName,
        CancellationToken cancellationToken) =>
        Provider(connection).ReadHeadAsync(Normalize(connection), repository, refName, cancellationToken);

    /// <inheritdoc />
    public async Task<HostedFile[]> ReadFilesAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string commit,
        HostedFileRequest[] files, CancellationToken cancellationToken)
    {
        connection = Normalize(connection);
        IHostedGitProvider provider = Provider(connection);
        var objects = new GitObjectMemo();
        var read = new HostedFile[files.Length];
        for (int index = 0; index < files.Length; index++)
        {
            GitFileAtCommit file = await provider.ReadFileAsync(connection, repository, commit, files[index].Path, files[index].SizeLimit,
                objects, cancellationToken).ConfigureAwait(false);
            read[index] = new(files[index].Path, file.Bytes, file.LastChange);
        }

        return read;
    }

    /// <summary>
    /// Canonicalizes the endpoint before it can select credentials or provider routes.
    /// </summary>
    internal static Uri NormalizeEndpoint(string provider, Uri address)
    {
        if (!HostedServiceAddress.IsCleanHttps(address) || !address.IsDefaultPort)
        {
            throw WorkspaceProviderException.Invalid("Use an HTTPS provider endpoint without credentials, a query, or a fragment.");
        }

        if (provider == "GitHub" && address.Host == "github.com" && address.AbsolutePath == "/")
        {
            return new Uri("https://github.com/");
        }

        if (provider == "AzureDevOps" && AdoRepositoryAddress.NormalizeOrganizationEndpoint(address) is { } endpoint)
        {
            return endpoint;
        }

        throw WorkspaceProviderException.Invalid("Use https://github.com or an Azure DevOps Services organization.");
    }

    private static WorkspaceProviderConnection Normalize(WorkspaceProviderConnection connection) =>
        connection with { ServiceUrl = NormalizeEndpoint(connection.Provider, connection.ServiceUrl) };

    private IHostedGitProvider Provider(WorkspaceProviderConnection connection) => connection.Provider switch
    {
        "GitHub" => _gitHub.Value,
        "AzureDevOps" => _ado.Value,
        _ => throw WorkspaceProviderException.Unavailable("The provider connection is unsupported.")
    };
}
