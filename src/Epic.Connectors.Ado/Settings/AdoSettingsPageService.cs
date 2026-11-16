using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Configuration;

namespace Epic.Connectors.Ado.Settings;

/// <summary>
/// Publishes the Azure DevOps settings page: the organization, the comment writing style and whether the host
/// has an access token.
/// </summary>
/// <remarks>
/// The page shows that a token is configured, never the token. The service holds no state of its own.
/// </remarks>
public sealed class AdoSettingsPageService : IConfigurationOwner
{
    private const string ReadAction = "connector.ado.settings.read";
    private const string SaveAction = "connector.ado.settings.write";

    private readonly IAdoSettingsService _settings;
    private readonly Func<string?> _readToken;

    /// <summary>
    /// Creates the page on the settings service.
    /// </summary>
    /// <param name="settings">Reads and saves the preferences the page edits.</param>
    /// <param name="readToken">
    /// Returns the access token of the host, or <see langword="null"/> when none is configured. Only its
    /// presence is used.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="settings"/> or <paramref name="readToken"/> is <see langword="null"/>.
    /// </exception>
    public AdoSettingsPageService(IAdoSettingsService settings, Func<string?> readToken)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(readToken);
        _settings = settings;
        _readToken = readToken;
    }

    /// <inheritdoc/>
    public ConfigurationSpec DescribePage() => new(AdoSettingsService.OwnerId, "Azure DevOps", ReadAction, SaveAction,
    [
        new(AdoSettingsFields.OrganizationUrl, "Organization URL", "url"),
        new(AdoSettingsFields.CommentWritingStyle, "Comment writing style", "multiline", MaximumLength: AdoSettings.MaximumCommentWritingStyleLength),
        new(AdoSettingsFields.TokenConfigured, "Access token configured", "status", ReadOnly: true)
    ]);

    /// <inheritdoc/>
    public async ValueTask<JsonElement> GetValuesAsync(CancellationToken cancellationToken) =>
        ToValues(await _settings.GetSettingsAsync(cancellationToken).ConfigureAwait(false));

    /// <inheritdoc/>
    /// <exception cref="ArgumentException">
    /// <paramref name="values"/> is no object with an organization URL (text or null) and a comment writing
    /// style (text), the URL is not absolute, or the settings refuse one of the two values. The settings tool
    /// shows the message of this exception to the user, so it names no parameter.
    /// </exception>
    public async ValueTask<JsonElement> SaveValuesAsync(JsonElement values, CancellationToken cancellationToken)
    {
        if (values.ValueKind != JsonValueKind.Object
            || !values.TryGetProperty(AdoSettingsFields.OrganizationUrl, out JsonElement url)
            || url.ValueKind is not (JsonValueKind.String or JsonValueKind.Null)
            || !values.TryGetProperty(AdoSettingsFields.CommentWritingStyle, out JsonElement style)
            || style.ValueKind != JsonValueKind.String)
        {
            throw new ArgumentException("Provide an organization URL and a comment writing style.");
        }

        // An empty field on the page means that no organization is chosen.
        Uri? organization = null;
        if (url.GetString() is { } text && !string.IsNullOrWhiteSpace(text)
            && !Uri.TryCreate(text.Trim(), UriKind.Absolute, out organization))
        {
            throw new ArgumentException("Use an absolute HTTPS organization URL.");
        }

        AdoSettings saved = await _settings.SaveSettingsAsync(organization, style.GetString() ?? string.Empty, cancellationToken).ConfigureAwait(false);
        return ToValues(saved);
    }

    /// <summary>
    /// Writes the values the page shows, in the names of its fields.
    /// </summary>
    private JsonElement ToValues(AdoSettings settings) => JsonSerializer.SerializeToElement(new JsonObject
    {
        [AdoSettingsFields.OrganizationUrl] = settings.OrganizationUrl?.AbsoluteUri,
        [AdoSettingsFields.CommentWritingStyle] = settings.CommentWritingStyle,
        [AdoSettingsFields.TokenConfigured] = !string.IsNullOrWhiteSpace(_readToken())
    });
}
