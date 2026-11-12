using System.Text.Json;

namespace Epic.Configuration;

/// <summary>
/// Stores specifications and JSON values without depending on their owners' models.
/// </summary>
public interface IConfigurationStorage
{
    /// <summary>
    /// Publishes selected owners' current specifications without replacing saved values.
    /// </summary>
    ValueTask SaveSpecificationsAsync(IReadOnlyCollection<ConfigurationSpec> specifications, CancellationToken cancellationToken);

    /// <summary>
    /// Limits discovery to selected owners even when other specifications remain stored.
    /// </summary>
    ValueTask<IReadOnlyList<ConfigurationSpec>> ListSpecificationsAsync(IReadOnlyCollection<string> ownerIds, CancellationToken cancellationToken);

    /// <summary>
    /// Lets an owner distinguish unconfigured preferences from a saved document.
    /// </summary>
    ValueTask<JsonElement?> GetValuesAsync(string ownerId, CancellationToken cancellationToken);

    /// <summary>
    /// Replaces one owner document atomically after its owner validates the edit.
    /// </summary>
    ValueTask SaveValuesAsync(string ownerId, JsonElement values, CancellationToken cancellationToken);
}
