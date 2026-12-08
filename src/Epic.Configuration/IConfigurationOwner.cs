using System.Text.Json;

namespace Epic.Configuration;

/// <summary>Contributes owner-controlled settings through a shared discovery and editing contract.</summary>
public interface IConfigurationOwner
{
    /// <summary>Allows discovery before any settings or credential access.</summary>
    ConfigurationSpec DescribePage();
    /// <summary>Returns only values that the page allows a caller to see.</summary>
    ValueTask<JsonElement> GetValuesAsync(CancellationToken cancellationToken);
    /// <summary>Delegates validation and saving to the settings owner.</summary>
    /// <exception cref="ConfigurationRequestException">The submitted values violate an owner rule.</exception>
    ValueTask<JsonElement> SaveValuesAsync(JsonElement values, CancellationToken cancellationToken);
}
