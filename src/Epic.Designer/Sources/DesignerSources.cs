using Epic.Designer.Contracts;
using Epic.Designer.Domain;
using Epic.Workspace.Contracts;

namespace Epic.Designer;

/// <summary>
/// Admits hosted sources and verifies current provider access.
/// </summary>
public sealed class DesignerSources(IDesignerStore<IDesignerSourceReader, IDesignerSourceWriter> store,
    IWorkspaceCatalogQueryService catalog, IWorkspaceProviderConnections providers, IWorkspaceHostedCheckoutBinding checkouts, IHostedGitSourceReader git,
    HostedSourceAccess access, TimeProvider clock) : IDesignerSources
{
    /// <inheritdoc />
    public Task<DesignerProvider[]> ListProvidersAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        return Task.FromResult(providers.List(workspaceId, cancellationToken).Select(MapProvider).ToArray());
    }

    /// <inheritdoc />
    public Task<DesignerProvider> RegisterProviderAsync(RegisterDesignerProvider request, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, request.WorkspaceId, cancellationToken);
        string provider = DesignerRules.Text(request.Provider, "Provider").ToLowerInvariant() switch
        {
            "github" => "GitHub",
            "ado" or "azuredevops" => "AzureDevOps",
            _ => throw new DesignerValidationException("Choose GitHub or Azure DevOps.")
        };
        Uri url = git.NormalizeServiceUrl(provider, request.ServiceUrl);
        return Task.FromResult(MapProvider(providers.Register(request.WorkspaceId, provider, url, cancellationToken)
            ?? throw new DesignerNotFoundException("The workspace is unavailable.")));
    }

    /// <inheritdoc />
    public async Task<GitSourceDetail> RegisterSourceAsync(RegisterGitSource request, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, request.WorkspaceId, cancellationToken);
        WorkspaceProviderConnection connection = access.Connection(request.WorkspaceId, request.ProviderConnectionId, cancellationToken);
        ResolvedHostedRepository resolved = await git.ResolveAsync(connection, DesignerRules.Text(request.RepositoryLocator, "Repository locator"),
            cancellationToken).ConfigureAwait(false);
        return await store.WriteAsync(request.WorkspaceId, async writer =>
        {
            GitRepositorySource? existing = await writer.FindSourceAsync(request.WorkspaceId, connection.Id, resolved.Identity.Provider,
                resolved.Identity.NativeRepositoryId, cancellationToken).ConfigureAwait(false);
            var source = new GitRepositorySource(existing?.Id ?? Guid.NewGuid(), request.WorkspaceId, connection.Id,
                resolved.Identity.Provider, resolved.Identity.Organization, resolved.Identity.NativeRepositoryId, resolved.Locator, resolved.Name);
            if (source != existing)
            {
                await writer.SaveAsync(source, cancellationToken).ConfigureAwait(false);
            }

            return DesignerViews.Map(source);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<GitSourceCatalog> ListSourcesAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        GitRepositorySource[] candidates = await store.ReadAsync(workspaceId,
            reader => reader.SourcesAsync(workspaceId, null, cancellationToken), cancellationToken).ConfigureAwait(false);
        HostedSourceAccess.VisibleSources visible = await access.VisibleAsync(candidates, cancellationToken).ConfigureAwait(false);
        return new(candidates.Where(source => visible.Sources.ContainsKey(source.Id)).Select(source => DesignerViews.Map(visible.Sources[source.Id])).ToArray(),
            visible.EvidenceUnavailable);
    }

    /// <inheritdoc />
    public Task<GitSourceInspection> InspectSourceAsync(Guid workspaceId, Guid sourceId, string refName,
        CancellationToken cancellationToken) => InspectSourceAsync(workspaceId, sourceId, refName, null, cancellationToken);

    /// <inheritdoc />
    public async Task<GitSourceInspection> InspectSourceAsync(Guid workspaceId, Guid sourceId, string refName,
        IProgress<DesignerProgress>? progress, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        refName = GitSourceInput.Ref(refName);
        GitRepositorySource source = await store.ReadAsync(workspaceId,
            reader => DesignerRules.GetSourceAsync(reader, workspaceId, sourceId, cancellationToken), cancellationToken).ConfigureAwait(false);
        progress?.Report(new(0, 2, "Checking access to the hosted repository."));
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) =
            await access.ResolveAsync(source, cancellationToken).ConfigureAwait(false);
        progress?.Report(new(1, 2, "Reading the branch head."));
        string commit = GitSourceInput.Commit(await git.ReadHeadAsync(connection, repository, refName, cancellationToken).ConfigureAwait(false));
        progress?.Report(new(2, 2, "Read the branch head."));
        GitSourceBaseline? previous = await store.ReadAsync(workspaceId,
            reader => reader.LatestScanAsync(workspaceId, sourceId, refName, cancellationToken), cancellationToken).ConfigureAwait(false);
        return new(DesignerViews.Map(HostedSourceAccess.Current(source, repository)), previous is null ? null : DesignerViews.Map(previous), new(refName, commit, clock.GetUtcNow()));
    }

    /// <inheritdoc />
    public async Task BindCheckoutAsync(Guid workspaceId, Guid repositoryId, Guid sourceId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        GitRepositorySource source = await store.ReadAsync(workspaceId,
            reader => DesignerRules.GetSourceAsync(reader, workspaceId, sourceId, cancellationToken), cancellationToken).ConfigureAwait(false);
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) =
            await access.ResolveAsync(source, cancellationToken).ConfigureAwait(false);
        try
        {
            if (!await checkouts.TryBindAsync(workspaceId, repositoryId, connection, repository.Identity, cancellationToken).ConfigureAwait(false))
            {
                throw new DesignerConflictException("The checkout's origin could not be verified as the selected hosted repository.");
            }
        }
        catch (WorkspaceProviderException error)
        {
            throw ProviderFailures.ToDesigner(error);
        }
    }

    private static DesignerProvider MapProvider(WorkspaceProviderConnection value) => new(value.Id, value.Provider, value.ServiceUrl);
}
