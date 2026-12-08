using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Configuration;

namespace Epic.Connectors.Ado.Settings;

/// <summary>
/// Keeps the Azure DevOps preferences in the configuration storage, under the connector's own owner id.
/// </summary>
/// <remarks>
/// The service holds no state of its own and is as safe to share between threads as its storage.
/// </remarks>
public sealed class AdoSettingsService : IAdoSettingsService
{
    /// <summary>
    /// The owner id under which the preferences are stored and their page is published. Several modules use
    /// Azure DevOps and share this one document.
    /// </summary>
    public const string OwnerId = "connector.ado";

    private readonly IConfigurationStorage _storage;

    /// <summary>
    /// Creates the service on a configuration storage.
    /// </summary>
    /// <param name="storage">The storage that holds one JSON document per owner.</param>
    /// <exception cref="ArgumentNullException"><paramref name="storage"/> is <see langword="null"/>.</exception>
    public AdoSettingsService(IConfigurationStorage storage)
    {
        ArgumentNullException.ThrowIfNull(storage);
        _storage = storage;
    }

    /// <inheritdoc/>
    public async ValueTask<AdoSettings> GetSettingsAsync(CancellationToken cancellationToken)
    {
        JsonElement? values = await _storage.GetValuesAsync(OwnerId, cancellationToken).ConfigureAwait(false);
        return values is { ValueKind: JsonValueKind.Object } document
            ? new AdoSettings(ReadOrganizationUrl(document), ReadCommentWritingStyle(document))
            : new AdoSettings();
    }

    /// <inheritdoc/>
    /// <exception cref="ConfigurationRequestException">The organization or writing style violates a settings rule.</exception>
    public async ValueTask<AdoSettings> SaveSettingsAsync(Uri? organizationUrl, string commentWritingStyle, CancellationToken cancellationToken)
    {
        AdoSettings settings;
        try
        {
            settings = new AdoSettings(organizationUrl, commentWritingStyle);
        }
        catch (ArgumentException error) when (error is not ArgumentNullException)
        {
            throw new ConfigurationRequestException(error.Message, innerException: error);
        }
        var document = new JsonObject
        {
            [AdoSettingsFields.OrganizationUrl] = settings.OrganizationUrl?.AbsoluteUri,
            [AdoSettingsFields.CommentWritingStyle] = settings.CommentWritingStyle
        };
        await _storage.SaveValuesAsync(OwnerId, JsonSerializer.SerializeToElement(document), cancellationToken).ConfigureAwait(false);
        return settings;
    }

    /// <summary>
    /// Reads the stored organization, and nothing when the value is missing, malformed or not trusted.
    /// </summary>
    /// <remarks>
    /// Every operation reads the settings first, so a stored value that cannot be used must not fail the read.
    /// It counts as not configured.
    /// </remarks>
    private static Uri? ReadOrganizationUrl(JsonElement document) =>
        document.TryGetProperty(AdoSettingsFields.OrganizationUrl, out JsonElement url)
        && url.ValueKind == JsonValueKind.String
        && Uri.TryCreate(url.GetString(), UriKind.Absolute, out Uri? stored)
        && AdoOrganizationUrl.TryCreate(stored, out _)
            ? stored
            : null;

    /// <summary>
    /// Reads the stored writing style, and an empty text when the value is missing, no text or too long.
    /// </summary>
    private static string ReadCommentWritingStyle(JsonElement document) =>
        document.TryGetProperty(AdoSettingsFields.CommentWritingStyle, out JsonElement style)
        && style.ValueKind == JsonValueKind.String
        && style.GetString() is { Length: <= AdoSettings.MaximumCommentWritingStyleLength } text
            ? text
            : string.Empty;
}
