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
    : IWorkspaceHostedRepositories, IWorkspaceHostedRepositoryResolver, IDisposable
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
            throw WorkspaceProviderException.Unavailable("The provider returned a different repository.");
        }

        await provider.VerifyReadAsync(connection, repository, cancellationToken).ConfigureAwait(false);
        return repository;
    }

    /// <inheritdoc />
    public async Task<HostedRemoteIdentity?> ResolveOriginAsync(WorkspaceProviderConnection connection, string origin,
        CancellationToken cancellationToken)
    {
        connection = Normalize(connection);
        string? locator = connection.Provider switch
        {
            "GitHub" when GitHubRepositoryAddress.TryParse(origin, out GitHubRepositoryAddress? gitHub) => $"{gitHub.Owner}/{gitHub.Repository}",
            "AzureDevOps" when AdoRepositoryAddress.TryParse(origin, out AdoRepositoryAddress? ado)
                && NormalizeEndpoint("AzureDevOps", ado.OrganizationUrl) == connection.ServiceUrl => $"{ado.Project}/{ado.Repository}",
            _ => null
        };
        if (locator is null)
        {
            return null;
        }

        try
        {
            ResolvedHostedRepository repository = await ResolveAsync(connection, locator, cancellationToken).ConfigureAwait(false);
            return new(repository.Identity, repository.Locator, repository.CloneUrl);
        }
        catch (WorkspaceProviderException error) when (error.Failure == WorkspaceProviderFailure.NotFound)
        {
            return null;
        }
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

        if (provider == "AzureDevOps")
        {
            const string legacySuffix = ".visualstudio.com";
            string organization = address.Host switch
            {
                "dev.azure.com" => address.AbsolutePath.Trim('/'),
                string host when address.AbsolutePath == "/" && host.EndsWith(legacySuffix, StringComparison.Ordinal) => host[..^legacySuffix.Length],
                _ => ""
            };
            if (organization.Length != 0 && organization.All(character => char.IsAsciiLetterOrDigit(character) || character == '-'))
            {
                return new Uri($"https://dev.azure.com/{organization.ToLowerInvariant()}/");
            }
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
