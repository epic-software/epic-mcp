using Epic.Connectors.GitHub;
using Epic.Workspace.Contracts;

namespace Epic.Workspace.Data.Providers;

/// <summary>
/// Resolves hosted repositories by their stable identity and reads their branches, and their folders and
/// files at a pinned commit, on GitHub and on Azure DevOps Services.
/// </summary>
internal sealed class HostedRepositoryReader(Func<HostedProviderHttp> gitHub, Func<HostedProviderHttp> ado)
    : IWorkspaceHostedRepositories, IWorkspaceHostedRepositoryDiscovery, IWorkspaceHostedRepositoryResolver, IWorkspaceHostedCommitReader
{
    private const int MaximumReferenceLength = 1024;

    private readonly Lazy<IHostedGitProvider> _gitHub = new(() => new GitHubHostedGitProvider(gitHub()), LazyThreadSafetyMode.PublicationOnly);
    private readonly Lazy<IHostedGitProvider> _ado = new(() => new AdoHostedGitProvider(ado()), LazyThreadSafetyMode.PublicationOnly);

    /// <inheritdoc cref="IWorkspaceHostedRepositories.NormalizeServiceUrl" />
    public Uri NormalizeServiceUrl(string provider, Uri serviceUrl) => NormalizeEndpoint(provider, serviceUrl);

    /// <summary>
    /// Routes a supported HTTPS repository address without contacting a provider or reading a credential.
    /// </summary>
    public HostedRepositoryAddress ParseAddress(Uri address) =>
        HostedRepositoryAddressParser.TryParse(address, out HostedRepositoryAddress? parsed) ? parsed
            : throw WorkspaceProviderException.Invalid("Enter the HTTPS URL of a GitHub or Azure DevOps Services repository without credentials, a query, or a fragment.");

    /// <summary>
    /// Lists repositories through the selected workspace connection after normalizing its endpoint.
    /// </summary>
    public Task<ResolvedHostedRepository[]> ListAsync(WorkspaceProviderConnection connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        connection = Normalize(connection);
        return Provider(connection).ListAsync(connection, cancellationToken);
    }

    /// <summary>
    /// Lists one page of repositories through the selected workspace connection after normalizing its endpoint.
    /// </summary>
    /// <inheritdoc />
    public async Task<HostedRepositoryPage> ListPageAsync(WorkspaceProviderConnection connection, string? cursor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        connection = Normalize(connection);
        return await Provider(connection).ListPageAsync(connection, cursor, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ResolvedHostedRepository> ResolveAsync(WorkspaceProviderConnection connection, string locator,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        connection = Normalize(connection);
        IHostedGitProvider provider = Provider(connection);
        ResolvedHostedRepository repository = await provider.FindAsync(connection, locator, cancellationToken).ConfigureAwait(false);
        return await VerifiedAsync(provider, connection, repository, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ResolvedHostedRepository> ResolveByIdAsync(WorkspaceProviderConnection connection, string nativeRepositoryId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        connection = Normalize(connection);
        IHostedGitProvider provider = Provider(connection);
        ResolvedHostedRepository repository = await provider.FindByIdAsync(connection, nativeRepositoryId, cancellationToken).ConfigureAwait(false);
        if (repository.Identity.NativeRepositoryId != nativeRepositoryId)
        {
            throw WorkspaceProviderException.InvalidMetadata("The provider returned a different repository.");
        }

        return await VerifiedAsync(provider, connection, repository, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Returns a found repository once its code was read, because a caller takes a find as proof of that. A
    /// disabled repository fails before the read: a provider refuses its code, and that refusal would be taken for
    /// one of the credential.
    /// </summary>
    private static async Task<ResolvedHostedRepository> VerifiedAsync(IHostedGitProvider provider, WorkspaceProviderConnection connection,
        ResolvedHostedRepository repository, CancellationToken cancellationToken)
    {
        RequireEnabled(repository);
        await provider.VerifyReadAsync(connection, repository, cancellationToken).ConfigureAwait(false);
        return repository;
    }

    /// <summary>
    /// Refuses a repository that the provider states is disabled before a credential is asked for. A listing can
    /// return one, and a read of its code would only cost a request and a refused credential.
    /// </summary>
    private static void RequireEnabled(ResolvedHostedRepository repository)
    {
        if (repository.IsDisabled)
        {
            throw WorkspaceProviderException.RepositoryDisabled("The provider states that this repository is disabled.");
        }
    }

    /// <summary>
    /// Resolves an origin's hosted repository identity from metadata before any code or commit read.
    /// </summary>
    /// <inheritdoc />
    public async Task<HostedRemoteIdentity?> ResolveOriginAsync(WorkspaceProviderConnection connection, string origin,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        cancellationToken.ThrowIfCancellationRequested();
        connection = Normalize(connection);
        string? locator = connection.Provider switch
        {
            "GitHub" when GitHubRepositoryAddress.TryParse(origin, out GitHubRepositoryAddress? gitHub) => $"{gitHub.Owner}/{gitHub.Repository}",
            "AzureDevOps" when AzureDevOpsOrigin.TryParse(origin, out AzureDevOpsOrigin? ado)
                && HostedServiceAddress.Normalize("AzureDevOps", ado.OrganizationUrl) == connection.ServiceUrl => $"{ado.Project}/{ado.Repository}",
            _ => null
        };
        if (locator is null)
        {
            return null;
        }

        try
        {
            // A confirmed identity mismatch must survive a later failure to read code. A disabled repository is
            // therefore returned and marked, so the caller compares the identity before it stops.
            IHostedGitProvider provider = Provider(connection);
            ResolvedHostedRepository repository = await provider.FindAsync(connection, locator, cancellationToken).ConfigureAwait(false);
            return new HostedRemoteIdentity(repository.Identity, repository.Locator, repository.CloneUrl)
            {
                BrowserAddress = provider.BrowserAddress(connection, repository),
                IsDisabled = repository.IsDisabled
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
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(commit);
        connection = Normalize(connection);
        return Provider(connection).VerifyCommitAsync(connection, nativeRepositoryId, commit.Value, cancellationToken);
    }

    /// <summary>
    /// Reads the head of a branch after checking its name, so a reference a caller wrote cannot steer the read to
    /// another route. A reference that is not a fully qualified branch Git can hold, or that is too long, is refused
    /// as <see cref="WorkspaceProviderFailure.InvalidRequest"/> before a credential is asked for.
    /// </summary>
    /// <inheritdoc />
    public async Task<string> ReadHeadAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string refName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(repository);
        if (refName is null || refName.Length > MaximumReferenceLength || !GitBranchName.IsValid(refName))
        {
            throw WorkspaceProviderException.Invalid(
                "Use a fully qualified branch that Git can hold, such as refs/heads/main, of at most 1,024 characters.");
        }

        RequireEnabled(repository);
        connection = Normalize(connection);
        return await Provider(connection).ReadHeadAsync(connection, repository, refName, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads the files after checking the commit and each path and size limit, so nothing a caller wrote reaches a
    /// provider route unchecked. One request that is not valid refuses the whole read before a credential is asked for.
    /// </summary>
    /// <inheritdoc />
    public async Task<HostedFile[]> ReadFilesAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string commit,
        HostedFileRequest[] files, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(files);
        if (!GitObjectId.TryParse(commit, out GitObjectId? pinned))
        {
            throw WorkspaceProviderException.Invalid("Use the full ID of the commit to read files from.");
        }

        foreach (HostedFileRequest? file in files)
        {
            // An empty path is the root of the repository, which is a folder.
            if (file?.Path is "")
            {
                throw WorkspaceProviderException.Invalid("Name the file to read by its path inside the repository.");
            }

            RequirePath(file?.Path);
            RequireSizeLimit(file!.SizeLimit);
        }

        RequireEnabled(repository);
        connection = Normalize(connection);
        IHostedGitProvider provider = Provider(connection);
        var objects = new GitObjectMemo();
        var read = new HostedFile[files.Length];
        for (int index = 0; index < files.Length; index++)
        {
            GitFileAtCommit file = await provider.ReadFileAsync(connection, repository, pinned.Value, files[index].Path, files[index].SizeLimit,
                objects, cancellationToken).ConfigureAwait(false);
            read[index] = new(files[index].Path, file.Bytes, file.LastChange);
        }

        return read;
    }

    /// <summary>
    /// Lists the branches and passes on only names that Git can hold, so a name a provider made up cannot
    /// steer a later read of a branch from this list.
    /// </summary>
    /// <inheritdoc />
    public async Task<HostedBranch[]> ListBranchesAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(repository);
        RequireEnabled(repository);
        connection = Normalize(connection);
        HostedBranch[] branches = await Provider(connection).ListBranchesAsync(connection, repository, cancellationToken).ConfigureAwait(false);
        return branches.All(branch => GitBranchName.IsValid(branch.RefName)) ? branches
            : throw WorkspaceProviderException.InvalidMetadata("The provider returned an invalid branch name.");
    }

    /// <summary>
    /// Reads the entries of a folder after checking the commit, the path and the size limit, so nothing a caller
    /// wrote reaches a provider route unchecked. The paths of the answer are checked as well: each lies below
    /// the folder, at the depth that was asked for, and is returned once.
    /// </summary>
    /// <inheritdoc />
    public async Task<HostedTree> ReadTreeAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string commit,
        HostedTreeRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(request);
        if (!GitObjectId.TryParse(commit, out GitObjectId? pinned))
        {
            throw WorkspaceProviderException.Invalid("Use the full ID of the commit to read.");
        }

        RequirePath(request.Path);
        RequireSizeLimit(request.SizeLimit);
        RequireEnabled(repository);
        connection = Normalize(connection);
        HostedTree tree = await Provider(connection).ReadTreeAsync(connection, repository, pinned.Value, request, cancellationToken)
            .ConfigureAwait(false);
        string prefix = request.Path.Length == 0 ? "" : request.Path + "/";
        var returned = new HashSet<string>(StringComparer.Ordinal);
        foreach (HostedTreeEntry entry in tree.Entries)
        {
            if (!IsEntryBelow(entry.Path, prefix, request.Recursive) || !returned.Add(entry.Path))
            {
                throw WorkspaceProviderException.InvalidMetadata("The provider returned an invalid tree entry.");
            }
        }

        return tree;
    }

    /// <summary>
    /// Lists one page of the runs after checking its number, so a page that no provider is asked for costs nothing.
    /// </summary>
    /// <inheritdoc />
    public async Task<HostedRunPage> ListRunsAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, int page,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(repository);
        if (page is < 1 or > HostedRunPage.MaximumPage)
        {
            throw WorkspaceProviderException.Invalid("Ask for a page of runs from 1 to 100.");
        }

        RequireEnabled(repository);
        connection = Normalize(connection);
        return await Provider(connection).ListRunsAsync(connection, repository, page, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads one run with its jobs after checking its ID.
    /// </summary>
    /// <inheritdoc />
    public async Task<HostedRunDetail> ReadRunAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, long runId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(repository);
        if (runId <= 0)
        {
            throw WorkspaceProviderException.Invalid("Use the positive ID of the run to read.");
        }

        RequireEnabled(repository);
        connection = Normalize(connection);
        return await Provider(connection).ReadRunAsync(connection, repository, runId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Refuses a path that is null, too long, or has an empty, <c>.</c> or <c>..</c> segment, a backslash or a control
    /// character. The empty path passes, as the root of the repository.
    /// </summary>
    private static void RequirePath(string? path)
    {
        if (path is null || path.Length > HostedTreeRequest.MaximumPathLength
            || path.Length != 0 && path.Split('/').Any(segment =>
                segment is "" or "." or ".." || segment.Any(character => char.IsControl(character) || character == '\\')))
        {
            throw WorkspaceProviderException.Invalid("Use a forward-slash path inside the repository. An empty path names its root folder.");
        }
    }

    private static void RequireSizeLimit(int sizeLimit)
    {
        if (sizeLimit is <= 0 or > HostedTreeRequest.MaximumSizeLimit)
        {
            throw WorkspaceProviderException.Invalid("State the largest answer to accept, from 1 byte to 64 MiB.");
        }
    }

    /// <summary>
    /// Admits the path of an entry when it lies below the folder, at the depth that was asked for. A name may
    /// hold any character Git allows in a file name. An empty, current or parent segment is no name.
    /// </summary>
    private static bool IsEntryBelow(string path, string prefix, bool everyLevel)
    {
        if (!path.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        string[] segments = path[prefix.Length..].Split('/');
        return (everyLevel || segments.Length == 1) && segments.All(segment => segment is not ("" or "." or ".."));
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

        return HostedServiceAddress.Normalize(provider, address)
            ?? throw WorkspaceProviderException.Invalid("Use https://github.com or an Azure DevOps Services organization.");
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
