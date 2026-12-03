using Epic.Connectors.Ado;
using Epic.Connectors.GitHub;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.Logging;

namespace Epic.Workspace.Data.Providers;

/// <summary>
/// Resolves hosted repositories by their stable identity and reads their files at a pinned commit, on
/// GitHub and on Azure DevOps Services.
/// </summary>
/// <param name="client">The client for both providers. This reader owns it and disposes it.</param>
/// <param name="credentials">The operator's approval of a credential per workspace and endpoint.</param>
/// <param name="logger">Receives the failed provider reads, or null to log nothing.</param>
internal sealed class HostedRepositoryReader(HttpClient client, ProviderCredentialScopes credentials, ILogger? logger = null)
    : IWorkspaceHostedRepositories, IWorkspaceHostedRepositoryResolver, IWorkspaceHostedCommitReader, IDisposable
{
    private readonly IHostedGitProvider _gitHub = new GitHubHostedGitProvider(new HostedProviderHttp(client, credentials, logger));
    private readonly IHostedGitProvider _ado = new AdoHostedGitProvider(new HostedProviderHttp(client, credentials, logger));

    /// <inheritdoc />
    public Uri NormalizeServiceUrl(string provider, Uri serviceUrl) => NormalizeEndpoint(provider, serviceUrl);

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
    /// <returns>The observed identity, or null when the origin is unsupported or the repository is hidden.</returns>
    /// <exception cref="WorkspaceProviderException">The connection is invalid or the metadata could not be verified.</exception>
    public async Task<HostedRemoteIdentity?> ResolveOriginAsync(WorkspaceProviderConnection connection, string origin,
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
            ResolvedHostedRepository repository = await Provider(connection).FindAsync(connection, locator, cancellationToken).ConfigureAwait(false);
            return new(repository.Identity, repository.Locator, repository.CloneUrl);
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
    /// <returns>The canonical service endpoint that confirmed the commit.</returns>
    /// <exception cref="ArgumentException">The commit is not a full Git object ID.</exception>
    /// <exception cref="WorkspaceProviderException">The provider could not confirm the requested commit.</exception>
    public async Task<Uri> VerifyCommitAsync(WorkspaceProviderConnection connection, string nativeRepositoryId, string commit, CancellationToken cancellationToken)
    {
        if (!GitObjectId.IsFull(commit))
        {
            throw new ArgumentException("Supply the full Git commit SHA under review.", nameof(commit));
        }

        connection = Normalize(connection);
        await Provider(connection).VerifyCommitAsync(connection, nativeRepositoryId, commit.ToLowerInvariant(), cancellationToken)
            .ConfigureAwait(false);
        return connection.ServiceUrl;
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

    /// <inheritdoc />
    public void Dispose() => client.Dispose();

    /// <summary>
    /// Canonicalizes the endpoint before it can select credentials or provider routes.
    /// </summary>
    internal static Uri NormalizeEndpoint(string provider, Uri address)
    {
        if (address is null || !address.IsAbsoluteUri || address.Scheme != Uri.UriSchemeHttps || !address.IsDefaultPort
            || address.UserInfo.Length != 0 || address.Query.Length != 0 || address.Fragment.Length != 0)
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
        "GitHub" => _gitHub,
        "AzureDevOps" => _ado,
        _ => throw WorkspaceProviderException.Unavailable("The provider connection is unsupported.")
    };
}
