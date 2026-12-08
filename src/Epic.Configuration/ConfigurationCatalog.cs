using System.Text.Json;

namespace Epic.Configuration;

/// <summary>
/// Validates contributed settings pages once and answers every page question from the live owners.
/// </summary>
/// <remarks>
/// Immutable after construction and safe for concurrent reads. The owners' live specifications are
/// authoritative for titles, fields and the read and save actions that permission checks demand. The copy
/// written by <see cref="InitializeAsync"/> is published for external readers only and is never read back,
/// so a rewritten storage row cannot change which capability a settings page demands.
/// </remarks>
public sealed class ConfigurationCatalog
{
    private readonly IConfigurationStorage _storage;
    private readonly Dictionary<string, IConfigurationOwner> _pages = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IWorkspaceConfigurationOwner> _workspacePages = new(StringComparer.Ordinal);

    /// <summary>
    /// Admits every contributed installation page or rejects the composition before any storage access.
    /// </summary>
    /// <param name="contributions">Selected settings owners; every page identity must have exactly one contribution.</param>
    /// <param name="storage">Persistence for the published specification copy and owner values.</param>
    /// <exception cref="InvalidOperationException">A page definition is invalid or a page identity is contributed more than once.</exception>
    public ConfigurationCatalog(IEnumerable<IConfigurationOwner> contributions, IConfigurationStorage storage)
        : this(contributions, [], storage)
    {
    }

    /// <summary>
    /// Admits every contributed page of both scopes or rejects the composition before any storage access.
    /// </summary>
    /// <param name="contributions">Selected owners of installation pages.</param>
    /// <param name="workspaceContributions">Selected owners of workspace pages.</param>
    /// <param name="storage">Persistence for the published specification copy and owner values.</param>
    /// <exception cref="InvalidOperationException">
    /// A page definition is invalid, its scope does not match the kind of its owner, or a page identity is
    /// contributed more than once. Both kinds of page share one identity space.
    /// </exception>
    public ConfigurationCatalog(IEnumerable<IConfigurationOwner> contributions,
        IEnumerable<IWorkspaceConfigurationOwner> workspaceContributions, IConfigurationStorage storage)
    {
        ArgumentNullException.ThrowIfNull(contributions);
        ArgumentNullException.ThrowIfNull(workspaceContributions);
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        foreach (IConfigurationOwner service in contributions)
        {
            _pages.Add(Admit(service.DescribePage(), ConfigurationScopes.Installation), service);
        }

        foreach (IWorkspaceConfigurationOwner service in workspaceContributions)
        {
            _workspacePages.Add(Admit(service.DescribePage(), ConfigurationScopes.Workspace), service);
        }
    }

    /// <summary>
    /// Publishes the admitted specifications for external readers.
    /// </summary>
    /// <param name="cancellationToken">Cancels the storage write.</param>
    /// <returns>Completion after the copy is written.</returns>
    public ValueTask InitializeAsync(CancellationToken cancellationToken) =>
        _storage.SaveSpecificationsAsync(Specifications().ToArray(), cancellationToken);

    /// <summary>
    /// Lists the live specifications of the selected owners of both scopes.
    /// </summary>
    /// <param name="cancellationToken">Checked before the list is built.</param>
    /// <returns>Specifications ordered by title, then page ID.</returns>
    /// <exception cref="OperationCanceledException">Cancellation was requested.</exception>
    public ValueTask<IReadOnlyList<ConfigurationSpec>> ListPagesAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<ConfigurationSpec> pages = Specifications()
            .OrderBy(page => page.Title, StringComparer.Ordinal).ThenBy(page => page.Id, StringComparer.Ordinal).ToArray();
        return ValueTask.FromResult(pages);
    }

    /// <summary>
    /// Returns the live specification that governs permission checks for one page.
    /// </summary>
    /// <param name="pageId">Selected page identifier.</param>
    /// <param name="cancellationToken">Checked before the owner is asked.</param>
    /// <returns>The owner's current specification; storage is not consulted.</returns>
    /// <exception cref="ConfigurationRequestException">No selected owner contributes the page.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested.</exception>
    public ValueTask<ConfigurationSpec> GetSpecificationAsync(string pageId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(_workspacePages.TryGetValue(pageId, out IWorkspaceConfigurationOwner? owner)
            ? owner.DescribePage()
            : GetService(pageId).DescribePage());
    }

    /// <summary>
    /// Reads the values of one page from its owner.
    /// </summary>
    /// <param name="pageId">Selected page identifier.</param>
    /// <param name="workspaceId">The workspace whose values are read. Required for a workspace page and ignored for an installation page.</param>
    /// <param name="cancellationToken">Cancels the owner's read.</param>
    /// <returns>The owner's current values.</returns>
    /// <exception cref="ConfigurationRequestException">No selected owner contributes the page, or a workspace page is read without a workspace.</exception>
    public ValueTask<JsonElement> GetValuesAsync(string pageId, Guid? workspaceId, CancellationToken cancellationToken) =>
        _workspacePages.TryGetValue(pageId, out IWorkspaceConfigurationOwner? owner)
            ? owner.GetValuesAsync(RequireWorkspace(workspaceId), cancellationToken)
            : GetService(pageId).GetValuesAsync(cancellationToken);

    /// <summary>
    /// Passes an edit of one page to its owner's validation and storage.
    /// </summary>
    /// <param name="pageId">Selected page identifier.</param>
    /// <param name="workspaceId">The workspace whose values are saved. Required for a workspace page and ignored for an installation page.</param>
    /// <param name="values">The edited values as one JSON object.</param>
    /// <param name="cancellationToken">Cancels the owner's save.</param>
    /// <returns>The values the owner saved.</returns>
    /// <exception cref="ConfigurationRequestException">No selected owner contributes the page, or a workspace page is saved without a workspace.</exception>
    public ValueTask<JsonElement> SaveValuesAsync(string pageId, Guid? workspaceId, JsonElement values, CancellationToken cancellationToken) =>
        _workspacePages.TryGetValue(pageId, out IWorkspaceConfigurationOwner? owner)
            ? owner.SaveValuesAsync(RequireWorkspace(workspaceId), values, cancellationToken)
            : GetService(pageId).SaveValuesAsync(values, cancellationToken);

    /// <summary>
    /// Resolves the owner of a selected installation page; stored specifications never enable owners absent from the selected modules.
    /// </summary>
    /// <param name="pageId">Selected page identifier.</param>
    /// <returns>The contributing owner.</returns>
    /// <exception cref="ConfigurationRequestException">No selected owner contributes the page as an installation page.</exception>
    public IConfigurationOwner GetService(string pageId) => _pages.TryGetValue(pageId, out IConfigurationOwner? service)
        ? service : throw new ConfigurationRequestException("Settings page is unavailable.");

    private IEnumerable<ConfigurationSpec> Specifications() =>
        _pages.Values.Select(owner => owner.DescribePage()).Concat(_workspacePages.Values.Select(owner => owner.DescribePage()));

    // Returns the page identity after checking the definition, its scope and that no page of either scope has the identity.
    private string Admit(ConfigurationSpec definition, string scope)
    {
        if (string.IsNullOrWhiteSpace(definition.Id) || string.IsNullOrWhiteSpace(definition.Title)
            || string.IsNullOrWhiteSpace(definition.ReadAction) || string.IsNullOrWhiteSpace(definition.SaveAction)
            || definition.Scope != scope
            || definition.Fields.Select(field => field.Id).Distinct(StringComparer.Ordinal).Count() != definition.Fields.Length
            || definition.Fields.Any(field => string.IsNullOrWhiteSpace(field.Id) || string.IsNullOrWhiteSpace(field.Label)
                || field.Editor is not ("url" or "multiline" or "status" or "toggle" or "folder") || field.MaximumLength is <= 0
                || (field.Editor == "status" && !field.ReadOnly)))
        {
            throw new InvalidOperationException("Invalid settings page definition.");
        }

        return _pages.ContainsKey(definition.Id) || _workspacePages.ContainsKey(definition.Id)
            ? throw new InvalidOperationException("Duplicate settings page: " + definition.Id)
            : definition.Id;
    }

    private static Guid RequireWorkspace(Guid? workspaceId) => workspaceId is { } workspace && workspace != Guid.Empty
        ? workspace
        : throw new ConfigurationRequestException("This settings page belongs to a workspace. Provide workspaceId.");
}
