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
    private const int PageSize = 200;

    /// <inheritdoc />
    public async Task<GitSourceDetail> RegisterAsync(Guid workspaceId, ResolvedGitSource source, string? author, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        source = ProviderService.Admit(source);
        string provider = ProviderService.OfRepository(source.Provider);
        Guid service = ProviderService.IdentityOf(source.Provider, source.ServiceUrl);
        string nativeId = source.NativeRepositoryId;
        var admitted = new GitRepositorySource(Guid.NewGuid(), workspaceId, service, provider, source.ProviderOrganization, nativeId,
            source.RepositoryLocator, source.RepositoryName)
        {
            ServiceUrl = source.ServiceUrl.AbsoluteUri,
            RecordedAtUtc = clock.GetUtcNow(),
            RecordedBy = DesignerRules.Text(author, "Author")
        };
        return await store.WriteAsync(workspaceId, async writer =>
        {
            GitRepositorySource? existing = await writer.FindSourceAsync(workspaceId, service, provider, nativeId, cancellationToken)
                .ConfigureAwait(false);
            if (existing is not null && existing == admitted with
            { Id = existing.Id, RecordedAtUtc = existing.RecordedAtUtc, RecordedBy = existing.RecordedBy })
            {
                return DesignerViews.Map(existing);
            }

            GitRepositorySource saved = admitted with { Id = existing?.Id ?? admitted.Id };
            await writer.SaveAsync(saved, cancellationToken).ConfigureAwait(false);
            return DesignerViews.Map(saved);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<RecordedGitSources> ListAsync(Guid workspaceId, int skip, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        if (skip < 0)
        {
            throw new DesignerValidationException("The number of sources to skip must be 0 or more.");
        }

        GitRepositorySource[] sources = await store.ReadAsync(workspaceId,
            reader => reader.SourcePageAsync(workspaceId, skip, PageSize + 1, cancellationToken), cancellationToken).ConfigureAwait(false);
        return new([.. sources.Take(PageSize).Select(DesignerViews.Map)], sources.Length > PageSize ? checked(skip + PageSize) : null);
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
