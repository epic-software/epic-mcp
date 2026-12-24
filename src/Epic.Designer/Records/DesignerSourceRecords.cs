using Epic.Designer.Contracts;
using Epic.Designer.Domain;
using Epic.Workspace.Contracts;

namespace Epic.Designer;

/// <summary>
/// Stores Git sources as PCs resolved them. It asks no provider.
/// </summary>
/// <param name="store">The store of the sources.</param>
/// <param name="catalog">The workspaces that the installation serves.</param>
/// <param name="clock">The clock that dates a registration.</param>
public sealed class DesignerSourceRecords(IDesignerStore<IDesignerSourceReader, IDesignerSourceWriter> store, IWorkspaceCatalogQueryService catalog,
    TimeProvider clock) : IDesignerSourceRecords
{
    /// <inheritdoc />
    public async Task<GitSourceDetail> RegisterAsync(Guid workspaceId, ResolvedGitSource source, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        ProviderService.Require(source.Provider, source.ServiceUrl);
        string provider = ProviderService.OfRepository(source.Provider);
        Guid service = ProviderService.IdentityOf(source.Provider, source.ServiceUrl);
        string nativeId = ProviderService.Label(source.NativeRepositoryId, "Repository ID");
        var admitted = new GitRepositorySource(Guid.NewGuid(), workspaceId, service, provider,
            ProviderService.Label(source.ProviderOrganization, "Organization"), nativeId,
            ProviderService.Label(source.RepositoryLocator, "Repository locator"), ProviderService.Label(source.RepositoryName, "Repository name"))
        {
            ServiceUrl = source.ServiceUrl.AbsoluteUri,
            RecordedAtUtc = clock.GetUtcNow()
        };
        return await store.WriteAsync(workspaceId, async writer =>
        {
            GitRepositorySource? existing = await writer.FindSourceAsync(workspaceId, service, provider, nativeId, cancellationToken)
                .ConfigureAwait(false);
            if (existing is not null && existing == admitted with { Id = existing.Id, RecordedAtUtc = existing.RecordedAtUtc })
            {
                return DesignerViews.Map(existing);
            }

            GitRepositorySource saved = admitted with { Id = existing?.Id ?? admitted.Id };
            await writer.SaveAsync(saved, cancellationToken).ConfigureAwait(false);
            return DesignerViews.Map(saved);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<GitSourceDetail[]> ListAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        GitRepositorySource[] sources = await store.ReadAsync(workspaceId, reader => reader.SourcesAsync(workspaceId, null, cancellationToken),
            cancellationToken).ConfigureAwait(false);
        return [.. sources.Select(DesignerViews.Map)];
    }

    /// <inheritdoc />
    public async Task<RecordedGitSource> ReadAsync(Guid workspaceId, Guid sourceId, string? refName, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        string? branch = refName is null ? null : GitSourceInput.Ref(refName);
        return await store.ReadAsync(workspaceId, async reader =>
        {
            GitRepositorySource source = await DesignerRules.GetSourceAsync(reader, workspaceId, sourceId, cancellationToken).ConfigureAwait(false);
            GitSourceBaseline? scan = branch is null
                ? null
                : await reader.LatestScanAsync(workspaceId, sourceId, branch, cancellationToken).ConfigureAwait(false);
            return new RecordedGitSource(DesignerViews.Map(source), scan is null ? null : DesignerViews.Map(scan));
        }, cancellationToken).ConfigureAwait(false);
    }
}
