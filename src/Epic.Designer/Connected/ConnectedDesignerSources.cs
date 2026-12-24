using Epic.Designer.Contracts;
using Epic.Designer.Domain;
using Epic.Workspace.Contracts;

namespace Epic.Designer;

/// <summary>
/// Works on the Git sources of the host a PC is connected to: the PC reads the provider, the host keeps the record.
/// </summary>
/// <param name="host">The sources of the host.</param>
/// <param name="local">The sources of this PC, which own the provider connections.</param>
/// <param name="connections">The provider connections of the workspace on this PC.</param>
/// <param name="access">Checks access at the provider with the credentials of this PC.</param>
/// <param name="git">The hosted Git reader.</param>
/// <param name="clock">The clock that dates a scan.</param>
public sealed class ConnectedDesignerSources(IDesignerSourceRecords host, IDesignerSources local, IWorkspaceProviderConnections connections,
    HostedSourceAccess access, IHostedGitSourceReader git, TimeProvider clock) : IDesignerSources
{
    private readonly HostSourceAccess _sources = new(connections, access);

    /// <inheritdoc />
    public Task<DesignerProvider[]> ListProvidersAsync(Guid workspaceId, CancellationToken cancellationToken) =>
        local.ListProvidersAsync(workspaceId, cancellationToken);

    /// <inheritdoc />
    /// <remarks>A provider connection belongs to the PC. The host gets none.</remarks>
    public Task<DesignerProvider> RegisterProviderAsync(RegisterDesignerProvider request, CancellationToken cancellationToken) =>
        local.RegisterProviderAsync(request, cancellationToken);

    /// <inheritdoc />
    public async Task<GitSourceDetail> RegisterSourceAsync(RegisterGitSource request, CancellationToken cancellationToken)
    {
        WorkspaceProviderConnection connection = access.Connection(request.WorkspaceId, request.ProviderConnectionId, cancellationToken);
        ResolvedHostedRepository resolved = await git.ResolveAsync(connection, DesignerRules.Text(request.RepositoryLocator, "Repository locator"),
            cancellationToken).ConfigureAwait(false);
        return await host.RegisterAsync(request.WorkspaceId, new(connection.Provider, connection.ServiceUrl, resolved.Identity.Organization,
            resolved.Identity.NativeRepositoryId, resolved.Locator, resolved.Name), cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    /// <remarks>The list is what the host recorded. No provider is asked, so none can be unavailable.</remarks>
    public async Task<GitSourceCatalog> ListSourcesAsync(Guid workspaceId, CancellationToken cancellationToken) =>
        new(await host.ListAsync(workspaceId, cancellationToken).ConfigureAwait(false), EvidenceUnavailable: false);

    /// <inheritdoc />
    public Task<GitSourceInspection> InspectSourceAsync(Guid workspaceId, Guid sourceId, string refName, CancellationToken cancellationToken) =>
        InspectSourceAsync(workspaceId, sourceId, refName, null, cancellationToken);

    /// <inheritdoc />
    public async Task<GitSourceInspection> InspectSourceAsync(Guid workspaceId, Guid sourceId, string refName, IProgress<DesignerProgress>? progress,
        CancellationToken cancellationToken)
    {
        refName = GitSourceInput.Ref(refName);
        RecordedGitSource recorded = await host.ReadAsync(workspaceId, sourceId, refName, cancellationToken).ConfigureAwait(false);
        progress?.Report(new(0, 2, "Checking access to the hosted repository."));
        (GitRepositorySource source, WorkspaceProviderConnection connection, ResolvedHostedRepository repository) =
            await _sources.OpenAsync(recorded.Source, cancellationToken).ConfigureAwait(false);
        progress?.Report(new(1, 2, "Reading the branch head."));
        string commit = GitSourceInput.Commit(await git.ReadHeadAsync(connection, repository, refName, cancellationToken).ConfigureAwait(false));
        progress?.Report(new(2, 2, "Read the branch head."));
        return new(DesignerViews.Map(HostedSourceAccess.Current(source, repository)), recorded.LatestRecordedScan,
            new(refName, commit, clock.GetUtcNow()));
    }

    /// <inheritdoc />
    /// <remarks>Not offered: a checkout is bound through a source of this PC.</remarks>
    public Task BindCheckoutAsync(Guid workspaceId, Guid repositoryId, Guid sourceId, CancellationToken cancellationToken) =>
        Task.FromException(new DesignerValidationException("A checkout is bound to a Git source of this PC, not to one of the host."));
}
