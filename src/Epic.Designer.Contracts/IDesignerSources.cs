namespace Epic.Designer.Contracts;

/// <summary>
/// Defines the Designer operations for sources.
/// </summary>
public interface IDesignerSources
{
    /// <summary>
    /// Lists the provider connections available to the selected workspace.
    /// </summary>
    DesignerProvider[] ListProviders(Guid workspaceId, CancellationToken cancellationToken);

    /// <summary>
    /// Registers a provider endpoint for the workspace's organization.
    /// </summary>
    DesignerProvider RegisterProvider(RegisterDesignerProvider request, CancellationToken cancellationToken);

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
    /// Binds a workspace checkout to the provider represented by a verified hosted source.
    /// </summary>
    Task BindCheckoutAsync(Guid workspaceId, Guid repositoryId, Guid sourceId, CancellationToken cancellationToken);
}
