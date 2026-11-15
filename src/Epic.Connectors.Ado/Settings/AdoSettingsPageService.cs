using System.Text.Json;
using Epic.Configuration;

namespace Epic.Connectors.Ado.Settings;

/// <summary>Contributes the Azure DevOps form while keeping its fields out of the host.</summary>
public sealed class AdoSettingsPageService(IAdoSettingsService settings, Func<string?> readToken) : IConfigurationOwner
{
    /// <inheritdoc/>
    public ConfigurationSpec DescribePage() => new(AdoSettingsService.OwnerId, "Azure DevOps", "connector.ado.settings.read", "connector.ado.settings.write", [
        new("azureDevOpsOrganizationUrl", "Organization URL", "url"),
        new("azureDevOpsCommentWritingStyle", "Comment writing style", "multiline", MaximumLength: AdoSettings.MaximumCommentWritingStyleLength),
        new("azureDevOpsPatConfigured", "Access token configured", "status", ReadOnly: true)
    ]);
    /// <inheritdoc/>
    public async ValueTask<JsonElement> GetValuesAsync(CancellationToken cancellationToken) => Project(await settings.GetSettingsAsync(cancellationToken));
    /// <inheritdoc/>
    public async ValueTask<JsonElement> SaveValuesAsync(JsonElement values, CancellationToken cancellationToken)
    {
        if (values.ValueKind != JsonValueKind.Object
            || !values.TryGetProperty("azureDevOpsOrganizationUrl", out JsonElement url) || url.ValueKind is not (JsonValueKind.String or JsonValueKind.Null)
            || !values.TryGetProperty("azureDevOpsCommentWritingStyle", out JsonElement style) || style.ValueKind != JsonValueKind.String)
        {
            throw new ArgumentException("Provide an organization URL and a comment writing style.");
        }

        Uri? organization = null;
        if (url.ValueKind != JsonValueKind.Null && !string.IsNullOrWhiteSpace(url.GetString()) && !Uri.TryCreate(url.GetString()!.Trim(), UriKind.Absolute, out organization))
        {
            throw new ArgumentException("Use an absolute HTTPS organization URL.");
        }

        AdoSettings value = await settings.SaveSettingsAsync(organization, style.GetString()!, cancellationToken);
        return Project(value);
    }
    private JsonElement Project(AdoSettings value) => JsonSerializer.SerializeToElement(new
    {
        azureDevOpsOrganizationUrl = value.AzureDevOpsOrganizationUrl?.AbsoluteUri,
        azureDevOpsCommentWritingStyle = value.AzureDevOpsCommentWritingStyle,
        azureDevOpsPatConfigured = !string.IsNullOrWhiteSpace(readToken())
    });
}
