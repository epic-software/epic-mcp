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

    /// <summary>
    /// Admits every contributed page or rejects the composition before any storage access.
    /// </summary>
    /// <param name="contributions">Selected settings owners; duplicates with an identical page are tolerated once.</param>
    /// <param name="storage">Persistence for the published specification copy and owner values.</param>
    /// <exception cref="InvalidOperationException">A page definition is invalid or two owners describe the same page differently.</exception>
    public ConfigurationCatalog(IEnumerable<IConfigurationOwner> contributions, IConfigurationStorage storage)
    {
        ArgumentNullException.ThrowIfNull(contributions);
        _storage = storage ?? throw new ArgumentNullException(nameof(storage));
        foreach (IConfigurationOwner service in contributions)
        {
            ConfigurationSpec definition = service.DescribePage();
            if (string.IsNullOrWhiteSpace(definition.Id) || string.IsNullOrWhiteSpace(definition.Title)
                || string.IsNullOrWhiteSpace(definition.ReadAction) || string.IsNullOrWhiteSpace(definition.SaveAction)
                || definition.Fields.Select(field => field.Id).Distinct(StringComparer.Ordinal).Count() != definition.Fields.Length
                || definition.Fields.Any(field => string.IsNullOrWhiteSpace(field.Id) || string.IsNullOrWhiteSpace(field.Label)
                    || field.Editor is not ("url" or "multiline" or "status" or "toggle") || field.MaximumLength is <= 0
                    || (field.Editor == "status" && !field.ReadOnly)))
            {
                throw new InvalidOperationException("Invalid settings page definition.");
            }

            if (_pages.TryGetValue(definition.Id, out IConfigurationOwner? previous))
            {
                if (JsonSerializer.Serialize(previous.DescribePage(), JsonSerializerOptions.Web) != JsonSerializer.Serialize(definition, JsonSerializerOptions.Web))
                {
                    throw new InvalidOperationException("Conflicting settings page: " + definition.Id);
                }
            }
            else
            {
                _pages.Add(definition.Id, service);
            }
        }
    }

    /// <summary>
    /// Publishes the admitted specifications for external readers.
    /// </summary>
    /// <param name="cancellationToken">Cancels the storage write.</param>
    /// <returns>Completion after the copy is written.</returns>
    public ValueTask InitializeAsync(CancellationToken cancellationToken) =>
        _storage.SaveSpecificationsAsync(_pages.Values.Select(owner => owner.DescribePage()).ToArray(), cancellationToken);

    /// <summary>
    /// Lists the live specifications of the selected owners.
    /// </summary>
    /// <param name="cancellationToken">Checked before the list is built.</param>
    /// <returns>Specifications ordered by title, then page ID.</returns>
    /// <exception cref="OperationCanceledException">Cancellation was requested.</exception>
    public ValueTask<IReadOnlyList<ConfigurationSpec>> ListPagesAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<ConfigurationSpec> pages = _pages.Values.Select(owner => owner.DescribePage())
            .OrderBy(page => page.Title, StringComparer.Ordinal).ThenBy(page => page.Id, StringComparer.Ordinal).ToArray();
        return ValueTask.FromResult(pages);
    }

    /// <summary>
    /// Returns the live specification that governs permission checks for one page.
    /// </summary>
    /// <param name="pageId">Selected page identifier.</param>
    /// <param name="cancellationToken">Checked before the owner is asked.</param>
    /// <returns>The owner's current specification; storage is not consulted.</returns>
    /// <exception cref="ArgumentException">No selected owner contributes the page.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested.</exception>
    public ValueTask<ConfigurationSpec> GetSpecificationAsync(string pageId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(GetService(pageId).DescribePage());
    }

    /// <summary>
    /// Resolves the owner of a selected page; stored specifications never enable owners absent from the selected modules.
    /// </summary>
    /// <param name="pageId">Selected page identifier.</param>
    /// <returns>The contributing owner.</returns>
    /// <exception cref="ArgumentException">No selected owner contributes the page.</exception>
    public IConfigurationOwner GetService(string pageId) => _pages.TryGetValue(pageId, out IConfigurationOwner? service)
        ? service : throw new ArgumentException("Settings page is unavailable.");
}
