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
    public DesignerProvider[] ListProviders(Guid workspaceId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        return providers.List(workspaceId, cancellationToken).Select(MapProvider).ToArray();
    }

    /// <inheritdoc />
    public DesignerProvider RegisterProvider(RegisterDesignerProvider request, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, request.WorkspaceId, cancellationToken);
        string provider = DesignerRules.Text(request.Provider, "Provider").ToLowerInvariant() switch
        {
            "github" => "GitHub",
            "ado" or "azuredevops" => "AzureDevOps",
            _ => throw new DesignerValidationException("Choose GitHub or Azure DevOps.")
        };
        Uri url = git.NormalizeServiceUrl(provider, request.ServiceUrl);
        return MapProvider(providers.Register(request.WorkspaceId, provider, url, cancellationToken)
            ?? throw new DesignerNotFoundException("The workspace is unavailable."));
    }

    /// <inheritdoc />
    public async Task<GitSourceDetail> RegisterSourceAsync(RegisterGitSource request, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, request.WorkspaceId, cancellationToken);
        WorkspaceProviderConnection connection = access.Connection(request.WorkspaceId, request.ProviderConnectionId, cancellationToken);
        ResolvedHostedRepository resolved = await git.ResolveAsync(connection, DesignerRules.Text(request.RepositoryLocator, "Repository locator"),
            cancellationToken).ConfigureAwait(false);
        return store.Write(writer =>
        {
            GitRepositorySource? existing = writer.FindSource(request.WorkspaceId, connection.Id, resolved.Identity.Provider,
                resolved.Identity.NativeRepositoryId);
            var source = new GitRepositorySource(existing?.Id ?? Guid.NewGuid(), request.WorkspaceId, connection.Id,
                resolved.Identity.Provider, resolved.Identity.Organization, resolved.Identity.NativeRepositoryId, resolved.Locator, resolved.Name);
            if (source != existing)
            {
                writer.Save(source);
            }

            return DesignerViews.Map(source);
        }, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<GitSourceCatalog> ListSourcesAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        GitRepositorySource[] candidates = store.Read(reader => reader.Sources(workspaceId), cancellationToken);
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
        GitRepositorySource source = store.Read(reader => DesignerRules.GetSource(reader, workspaceId, sourceId), cancellationToken);
        progress?.Report(new(0, 2, "Checking access to the hosted repository."));
        (WorkspaceProviderConnection connection, ResolvedHostedRepository repository) =
            await access.ResolveAsync(source, cancellationToken).ConfigureAwait(false);
        progress?.Report(new(1, 2, "Reading the branch head."));
        string commit = GitSourceInput.Commit(await git.ReadHeadAsync(connection, repository, refName, cancellationToken).ConfigureAwait(false));
        progress?.Report(new(2, 2, "Read the branch head."));
        GitSourceBaseline? previous = store.Read(reader => reader.LatestScan(workspaceId, sourceId, refName), cancellationToken);
        return new(DesignerViews.Map(HostedSourceAccess.Current(source, repository)), previous is null ? null : DesignerViews.Map(previous), new(refName, commit, clock.GetUtcNow()));
    }

    /// <inheritdoc />
    public async Task BindCheckoutAsync(Guid workspaceId, Guid repositoryId, Guid sourceId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        GitRepositorySource source = store.Read(reader => DesignerRules.GetSource(reader, workspaceId, sourceId), cancellationToken);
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
