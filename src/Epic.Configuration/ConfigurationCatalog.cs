using System.Text.Json;

namespace Epic.Configuration;

/// <summary>Discovers selected contributions and reconciles shared connector pages by stable identity.</summary>
public sealed class ConfigurationCatalog
{
    private readonly IConfigurationStorage storage;
    private readonly Dictionary<string, IConfigurationOwner> pages = new(StringComparer.Ordinal);
    /// <summary>Rejects conflicting contributions instead of silently choosing a different settings contract.</summary>
    public ConfigurationCatalog(IEnumerable<IConfigurationOwner> contributions, IConfigurationStorage storage)
    {
        this.storage = storage;
        foreach (var service in contributions)
        {
            var definition = service.DescribePage();
            if (string.IsNullOrWhiteSpace(definition.Id) || string.IsNullOrWhiteSpace(definition.Title)
                || string.IsNullOrWhiteSpace(definition.ReadAction) || string.IsNullOrWhiteSpace(definition.SaveAction)
                || definition.Fields.Select(field => field.Id).Distinct(StringComparer.Ordinal).Count() != definition.Fields.Length
                || definition.Fields.Any(field => string.IsNullOrWhiteSpace(field.Id) || string.IsNullOrWhiteSpace(field.Label)
                    || field.Editor is not ("url" or "multiline" or "status" or "toggle") || field.MaximumLength is <= 0
                    || (field.Editor == "status" && !field.ReadOnly)))
                throw new InvalidOperationException("Invalid settings page definition.");
            if (pages.TryGetValue(definition.Id, out var previous))
            {
                if (JsonSerializer.Serialize(previous.DescribePage(), JsonSerializerOptions.Web) != JsonSerializer.Serialize(definition, JsonSerializerOptions.Web))
                    throw new InvalidOperationException("Conflicting settings page: " + definition.Id);
            }
            else pages.Add(definition.Id, service);
        }
    }
    /// <summary>
    /// Refreshes owner specifications at startup while retaining saved configuration values.
    /// </summary>
    public ValueTask InitializeAsync(CancellationToken cancellationToken) =>
        storage.SaveSpecificationsAsync(pages.Values.Select(owner => owner.DescribePage()).ToArray(), cancellationToken);

    /// <summary>
    /// Reads the persisted specifications of selected owners without loading their values.
    /// </summary>
    public async ValueTask<IReadOnlyList<ConfigurationSpec>> ListPagesAsync(CancellationToken cancellationToken) =>
        (await storage.ListSpecificationsAsync(pages.Keys.ToArray(), cancellationToken))
            .OrderBy(page => page.Title, StringComparer.Ordinal).ThenBy(page => page.Id, StringComparer.Ordinal).ToArray();

    /// <summary>
    /// Resolves permission and form metadata from the stored specification for a selected owner.
    /// </summary>
    public async ValueTask<ConfigurationSpec> GetSpecificationAsync(string pageId, CancellationToken cancellationToken)
    {
        _ = GetService(pageId);
        return (await storage.ListSpecificationsAsync([pageId], cancellationToken)).SingleOrDefault()
            ?? throw new ArgumentException("Configuration specification is unavailable.");
    }

    /// <summary>
    /// Prevents stored specifications from enabling owners absent from the selected modules.
    /// </summary>
    public IConfigurationOwner GetService(string pageId) => pages.TryGetValue(pageId, out var service)
        ? service : throw new ArgumentException("Settings page is unavailable.");
}
