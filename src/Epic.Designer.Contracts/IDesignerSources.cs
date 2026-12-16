namespace Epic.Designer.Contracts;

/// <summary>
/// Defines the Designer operations for sources.
/// </summary>
public interface IDesignerSources
{
    /// <summary>
    /// Lists the provider connections available to the selected workspace.
    /// </summary>
    Task<DesignerProvider[]> ListProvidersAsync(Guid workspaceId, CancellationToken cancellationToken);

    /// <summary>
    /// Registers a provider endpoint for the workspace's organization.
    /// </summary>
    Task<DesignerProvider> RegisterProviderAsync(RegisterDesignerProvider request, CancellationToken cancellationToken);

    /// <summary>
    /// Resolves the hosted identity and registers it for evidence inspection.
    /// </summary>
    Task<GitSourceDetail> RegisterSourceAsync(RegisterGitSource request, CancellationToken cancellationToken);

    /// <summary>
    /// Lists registered hosted repositories visible to the caller.
    /// </summary>
    Task<GitSourceCatalog> ListSourcesAsync(Guid workspaceId, CancellationToken cancellationToken);

    /// <summary>
    /// Compares the current hosted ref with its latest recorded inspection.
    /// </summary>
    Task<GitSourceInspection> InspectSourceAsync(Guid workspaceId, Guid sourceId, string refName, CancellationToken cancellationToken);

    /// <summary>
    /// Compares the current hosted ref with its latest recorded inspection and reports each provider read as it starts.
    /// </summary>
    /// <param name="workspaceId">The workspace that registered the source.</param>
    /// <param name="sourceId">The registered hosted source.</param>
    /// <param name="refName">The fully qualified branch to read.</param>
    /// <param name="progress">Receives the stages of the inspection; null reports nothing.</param>
    /// <param name="cancellationToken">Stops the provider reads.</param>
    /// <returns>The source, its latest recorded scan and the current head.</returns>
    Task<GitSourceInspection> InspectSourceAsync(Guid workspaceId, Guid sourceId, string refName, IProgress<DesignerProgress>? progress,
        CancellationToken cancellationToken);

    /// <summary>
    /// Binds a workspace checkout to the provider represented by a verified hosted source.
    /// </summary>
    Task BindCheckoutAsync(Guid workspaceId, Guid repositoryId, Guid sourceId, CancellationToken cancellationToken);
}
