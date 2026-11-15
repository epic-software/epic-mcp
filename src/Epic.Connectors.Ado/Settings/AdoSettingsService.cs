using System.Text.Json;
using Epic.Configuration;

namespace Epic.Connectors.Ado.Settings;

/// <summary>Keeps connector validation with the connector while storage remains generic.</summary>
public sealed class AdoSettingsService(IConfigurationStorage storage) : IAdoSettingsService
{
    /// <summary>Provides stable ownership when several modules use Azure DevOps.</summary>
    public const string OwnerId = "connector.ado";
    /// <inheritdoc/>
    public async ValueTask<AdoSettings> GetSettingsAsync(CancellationToken cancellationToken)
    {
        JsonElement? values = await storage.GetValuesAsync(OwnerId, cancellationToken);
        if (values is null)
        {
            return new();
        }

        JsonElement value = values.Value;
        JsonElement url = value.GetProperty("azureDevOpsOrganizationUrl");
        Uri? stored = url.ValueKind == JsonValueKind.Null ? null : new Uri(url.GetString()!, UriKind.Absolute);
        return new(AdoOrganizationUrl.TryCreate(stored, out _) ? stored : null, value.GetProperty("azureDevOpsCommentWritingStyle").GetString()!);
    }
    /// <inheritdoc/>
    public async ValueTask<AdoSettings> SaveSettingsAsync(Uri? organizationUrl, string commentWritingStyle, CancellationToken cancellationToken)
    {
        var settings = new AdoSettings(organizationUrl, commentWritingStyle);
        JsonElement values = JsonSerializer.SerializeToElement(new { azureDevOpsOrganizationUrl = settings.AzureDevOpsOrganizationUrl?.AbsoluteUri, azureDevOpsCommentWritingStyle = settings.AzureDevOpsCommentWritingStyle });
        await storage.SaveValuesAsync(OwnerId, values, cancellationToken);
        return settings;
    }
}
