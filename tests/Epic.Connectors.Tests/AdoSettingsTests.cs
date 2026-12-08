using System.Text.Json;
using Epic.Configuration;
using Epic.Connectors.Ado.Settings;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins the two stored Azure DevOps settings (a trusted organization URL and a bounded writing style), how they
/// are stored and what their settings page shows.
/// </summary>
public sealed class AdoSettingsTests
{
    private readonly IConfigurationStorageMock _storage = IConfigurationStorage.Mock();
    private AdoSettingsService Sut => new(_storage);

    private const string Token = "secret-token-value";

    /// <summary>
    /// Starts empty and keeps both values exactly as authored.
    /// </summary>
    [Test]
    public async Task Constructor_PreservesTheOrganizationAndAuthoredWritingStyle()
    {
        // Arrange

        // Act
        var unconfigured = new AdoSettings();

        // Assert
        await Assert.That(unconfigured.OrganizationUrl).IsNull();
        await Assert.That(unconfigured.CommentWritingStyle).IsEqualTo("");

        var organization = new Uri("https://dev.azure.com/contoso");
        const string style = "Use short sentences.\r\nKeep the original wording.";
        var settings = new AdoSettings(organization, style);

        await Assert.That(settings.OrganizationUrl).IsSameReferenceAs(organization);
        await Assert.That(settings.CommentWritingStyle).IsEqualTo(style);
    }

    /// <summary>
    /// Compares settings by their values.
    /// </summary>
    [Test]
    public async Task Settings_WithTheSameValues_AreEqual()
    {
        // Arrange
        var first = new AdoSettings(new Uri("https://dev.azure.com/contoso"), "Style");

        // Act
        var second = new AdoSettings(new Uri("https://dev.azure.com/contoso"), "Style");

        // Assert
        await Assert.That(second).IsEqualTo(first);
        await Assert.That(new AdoSettings(new Uri("https://dev.azure.com/contoso"), "Other style")).IsNotEqualTo(first);
    }

    /// <summary>
    /// Rejects an organization URL that is not on Azure DevOps Services, and names the argument.
    /// </summary>
    [Test]
    [Arguments("relative/organization")]
    [Arguments("http://dev.azure.com/contoso")]
    [Arguments("https://user:password@dev.azure.com/contoso")]
    [Arguments("https://dev.azure.com/contoso?token=value")]
    [Arguments("https://dev.azure.com/contoso#fragment")]
    [Arguments("https://dev.azure.com:8443/contoso")]
    [Arguments("https://dev.azure.com.evil.test/contoso")]
    [Arguments("https://untrusted.example/contoso")]
    public async Task Constructor_RejectsInvalidOrganizationUrls(string url)
    {
        // Arrange
        var invalid = new Uri(url, UriKind.RelativeOrAbsolute);

        // Act
        Func<AdoSettings> act = () => new AdoSettings(invalid, "Style");

        // Assert
        ArgumentException error = (await Assert.That(act).ThrowsExactly<ArgumentException>())!;

        await Assert.That(error.ParamName).IsEqualTo("organizationUrl");
    }

    /// <summary>
    /// Caps the writing style at 1000 characters and rejects a missing one.
    /// </summary>
    [Test]
    public async Task Constructor_Accepts1000CharactersAndRejects1001()
    {
        // Arrange
        var organization = new Uri("https://dev.azure.com/original");
        string accepted = new('a', AdoSettings.MaximumCommentWritingStyleLength);

        // Act
        var actual = new AdoSettings(organization, accepted).CommentWritingStyle;

        // Assert
        await Assert.That(actual).IsEqualTo(accepted);
        ArgumentException error = (await Assert.That(() => new AdoSettings(organization, accepted + "b")).ThrowsExactly<ArgumentException>())!;
        await Assert.That(error.ParamName).IsEqualTo("commentWritingStyle");
        await Assert.That(error.Message).Contains("1000", StringComparison.Ordinal);
        await Assert.That(() => new AdoSettings(organization, null!)).ThrowsExactly<ArgumentNullException>();
    }

    /// <summary>
    /// Reads a stored document that this version cannot use as not configured, value by value, instead of
    /// failing. Every Azure DevOps operation reads the settings first.
    /// </summary>
    [Test]
    [Arguments("{}", null, "")]
    [Arguments("\"text\"", null, "")]
    [Arguments("[]", null, "")]
    [Arguments("{\"azureDevOpsOrganizationUrl\":5,\"azureDevOpsCommentWritingStyle\":\"Style\"}", null, "Style")]
    [Arguments("{\"azureDevOpsOrganizationUrl\":\"not a url\",\"azureDevOpsCommentWritingStyle\":\"Style\"}", null, "Style")]
    [Arguments("{\"azureDevOpsOrganizationUrl\":null,\"azureDevOpsCommentWritingStyle\":\"Style\"}", null, "Style")]
    [Arguments("{\"azureDevOpsOrganizationUrl\":\"https://dev.azure.com/contoso\"}", "https://dev.azure.com/contoso", "")]
    [Arguments("{\"azureDevOpsOrganizationUrl\":\"https://dev.azure.com/contoso\",\"azureDevOpsCommentWritingStyle\":7}", "https://dev.azure.com/contoso", "")]
    public async Task GetSettingsAsync_StoredDocumentThatCannotBeRead_CountsAsNotConfigured(string stored, string? organization, string style)
    {
        // Arrange
        var service = new AdoSettingsService(new Storage(stored));

        // Act
        AdoSettings settings = await service.GetSettingsAsync(CancellationToken.None);

        // Assert
        await Assert.That(settings.OrganizationUrl?.AbsoluteUri).IsEqualTo(organization);
        await Assert.That(settings.CommentWritingStyle).IsEqualTo(style);
    }

    /// <summary>
    /// Reads no document at all as not configured.
    /// </summary>
    [Test]
    public async Task GetSettingsAsync_NothingStored_IsNotConfigured()
    {
        // Arrange

        // Act
        AdoSettings settings = await Sut.GetSettingsAsync(CancellationToken.None);

        // Assert
        await Assert.That(settings).IsEqualTo(new AdoSettings());
    }

    /// <summary>
    /// Drops a stored writing style that is longer than the limit, instead of failing the read.
    /// </summary>
    [Test]
    public async Task GetSettingsAsync_StoredWritingStyleBeyondTheLimit_CountsAsEmpty()
    {
        // Arrange
        string stored = JsonSerializer.Serialize(new
        {
            azureDevOpsOrganizationUrl = "https://dev.azure.com/contoso",
            azureDevOpsCommentWritingStyle = new string('x', AdoSettings.MaximumCommentWritingStyleLength + 1)
        });

        using var values = JsonDocument.Parse(stored);
        _storage.GetValuesAsync(AdoSettingsService.OwnerId, Any()).Returns(values.RootElement.Clone());

        // Act
        AdoSettings settings = await Sut.GetSettingsAsync(CancellationToken.None);

        // Assert
        await Assert.That(settings.OrganizationUrl).IsEqualTo(new Uri("https://dev.azure.com/contoso"));
        await Assert.That(settings.CommentWritingStyle).IsEqualTo("");
    }

    /// <summary>
    /// Saves both values under their stored names and under the connector's owner id.
    /// </summary>
    [Test]
    public async Task SaveSettingsAsync_StoresBothValuesUnderTheirStoredNames()
    {
        // Arrange
        var storage = new Storage(null);
        var service = new AdoSettingsService(storage);

        // Act
        AdoSettings saved = await service.SaveSettingsAsync(new Uri("https://dev.azure.com/contoso"), "Style", CancellationToken.None);

        // Assert
        await Assert.That(saved).IsEqualTo(new AdoSettings(new Uri("https://dev.azure.com/contoso"), "Style"));
        await Assert.That(storage.Saved).IsEqualTo("{\"azureDevOpsOrganizationUrl\":\"https://dev.azure.com/contoso\",\"azureDevOpsCommentWritingStyle\":\"Style\"}");
        await Assert.That(await service.GetSettingsAsync(CancellationToken.None)).IsEqualTo(saved);
    }

    /// <summary>
    /// Stores a cleared organization as null, and saves nothing when a value is refused.
    /// </summary>
    [Test]
    public async Task SaveSettingsAsync_ClearsTheOrganizationAndSavesNothingThatIsRefused()
    {
        // Arrange
        var storage = new Storage(null);
        var service = new AdoSettingsService(storage);

        // Act
        await service.SaveSettingsAsync(null, "", CancellationToken.None);

        // Assert
        await Assert.That(storage.Saved).IsEqualTo("{\"azureDevOpsOrganizationUrl\":null,\"azureDevOpsCommentWritingStyle\":\"\"}");

        await Assert.That(async () =>
            await service.SaveSettingsAsync(new Uri("https://untrusted.example/contoso"), "Style", CancellationToken.None)).ThrowsExactly<ConfigurationRequestException>();
        await Assert.That(storage.Saves).IsEqualTo(1);
    }

    /// <summary>
    /// Describes the page with its three fields under the connector's owner id, without reading settings or
    /// the token.
    /// </summary>
    [Test]
    public async Task Page_DescribesItsFieldsWithoutReadingSettingsOrTheToken()
    {
        // Arrange
        var page = new AdoSettingsPageService(new AdoSettingsService(new Storage(null, failOnRead: true)),
            () => throw new InvalidOperationException("The token must remain unread."));

        // Act
        ConfigurationSpec spec = page.DescribePage();

        // Assert
        await Assert.That(spec.Id).IsEqualTo(AdoSettingsService.OwnerId);
        await Assert.That(spec.Fields.Select(field => field.Id)).IsEquivalentTo(new[] { "azureDevOpsOrganizationUrl", "azureDevOpsCommentWritingStyle", "azureDevOpsPatConfigured" }, CollectionOrdering.Matching);
        await Assert.That(spec.Fields[1].MaximumLength).IsEqualTo(AdoSettings.MaximumCommentWritingStyleLength);
        await Assert.That(spec.Fields[2].ReadOnly).IsTrue();
    }

    /// <summary>
    /// Shows whether a token is configured, and never the token itself.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Page_ShowsTheCredentialStatusAndKeepsTheTokenOutOfValues(bool configured)
    {
        // Arrange
        var page = new AdoSettingsPageService(
            new AdoSettingsService(new Storage("{\"azureDevOpsOrganizationUrl\":\"https://dev.azure.com/contoso\",\"azureDevOpsCommentWritingStyle\":\"Style\"}")),
            () => configured);

        JsonElement values = await page.GetValuesAsync(CancellationToken.None);

        // Act
        var actual = values.GetProperty("azureDevOpsOrganizationUrl").GetString();

        // Assert
        await Assert.That(actual).IsEqualTo("https://dev.azure.com/contoso");
        await Assert.That(values.GetProperty("azureDevOpsCommentWritingStyle").GetString()).IsEqualTo("Style");
        await Assert.That(values.GetProperty("azureDevOpsPatConfigured").GetBoolean()).IsEqualTo(configured);
        await Assert.That(values.GetRawText()).DoesNotContain(Token, StringComparison.Ordinal);
    }

    /// <summary>
    /// Saves the values of the page, reads an empty organization field as no organization and trims the URL.
    /// </summary>
    [Test]
    [Arguments("{\"azureDevOpsOrganizationUrl\":\" https://dev.azure.com/contoso \",\"azureDevOpsCommentWritingStyle\":\"Style\"}", "https://dev.azure.com/contoso")]
    [Arguments("{\"azureDevOpsOrganizationUrl\":\"\",\"azureDevOpsCommentWritingStyle\":\"Style\"}", null)]
    [Arguments("{\"azureDevOpsOrganizationUrl\":null,\"azureDevOpsCommentWritingStyle\":\"Style\"}", null)]
    public async Task Page_SavesItsValues(string submitted, string? organization)
    {
        // Arrange
        var storage = new Storage(null);
        var page = new AdoSettingsPageService(new AdoSettingsService(storage), () => false);
        using var document = JsonDocument.Parse(submitted);

        JsonElement values = await page.SaveValuesAsync(document.RootElement, CancellationToken.None);

        // Act
        var actual = values.GetProperty("azureDevOpsOrganizationUrl").GetString();

        // Assert
        await Assert.That(actual).IsEqualTo(organization);
        await Assert.That(values.GetProperty("azureDevOpsCommentWritingStyle").GetString()).IsEqualTo("Style");
        await Assert.That(storage.Saves).IsEqualTo(1);
    }

    /// <summary>
    /// Refuses values of the page that lack a field, have the wrong type or name no usable organization, and
    /// saves nothing. The page's own sentences reach the user as they are, without a parameter name.
    /// </summary>
    [Test]
    [Arguments("[]", "Provide an organization URL and a comment writing style.")]
    [Arguments("{\"azureDevOpsCommentWritingStyle\":\"Style\"}", "Provide an organization URL and a comment writing style.")]
    [Arguments("{\"azureDevOpsOrganizationUrl\":5,\"azureDevOpsCommentWritingStyle\":\"Style\"}", "Provide an organization URL and a comment writing style.")]
    [Arguments("{\"azureDevOpsOrganizationUrl\":null}", "Provide an organization URL and a comment writing style.")]
    [Arguments("{\"azureDevOpsOrganizationUrl\":null,\"azureDevOpsCommentWritingStyle\":5}", "Provide an organization URL and a comment writing style.")]
    [Arguments("{\"azureDevOpsOrganizationUrl\":\"relative/organization\",\"azureDevOpsCommentWritingStyle\":\"Style\"}", "Use an absolute HTTPS organization URL.")]
    public async Task Page_RefusesValuesItCannotSave(string submitted, string message)
    {
        // Arrange
        var storage = new Storage(null);
        var page = new AdoSettingsPageService(new AdoSettingsService(storage), () => false);
        using var document = JsonDocument.Parse(submitted);

        // Act
        Func<Task<JsonElement>> act = async () =>
            await page.SaveValuesAsync(document.RootElement, CancellationToken.None);

        // Assert
        ConfigurationRequestException error = (await Assert.That(act).ThrowsExactly<ConfigurationRequestException>())!;

        await Assert.That(error.Message).IsEqualTo(message);
        await Assert.That(storage.Saves).IsEqualTo(0);
    }

    /// <summary>
    /// Refuses an organization of the page that is no Azure DevOps Services address, in the words of the
    /// settings, and saves nothing.
    /// </summary>
    [Test]
    public async Task Page_RefusesAnOrganizationThatIsNotOnAzureDevOps()
    {
        // Arrange
        var storage = new Storage(null);
        var page = new AdoSettingsPageService(new AdoSettingsService(storage), () => false);
        using var document = JsonDocument.Parse(
            "{\"azureDevOpsOrganizationUrl\":\"https://untrusted.example/contoso\",\"azureDevOpsCommentWritingStyle\":\"Style\"}");

        // Act
        Func<Task<JsonElement>> act = async () =>
            await page.SaveValuesAsync(document.RootElement, CancellationToken.None);

        // Assert
        ConfigurationRequestException error = (await Assert.That(act).ThrowsExactly<ConfigurationRequestException>())!;

        await Assert.That(error.Message).StartsWith("Use https://dev.azure.com/{organization} or https://{organization}.visualstudio.com.", StringComparison.Ordinal);
        await Assert.That(storage.Saves).IsEqualTo(0);
    }

    /// <summary>
    /// Names the missing dependency when a settings service or page is built without it.
    /// </summary>
    [Test]
    public async Task Constructors_RejectMissingDependencies()
    {
        // Arrange

        // Act
        var service = new AdoSettingsService(new Storage(null));

        // Assert
        await Assert.That(((await Assert.That(() => new AdoSettingsService(null!)).ThrowsExactly<ArgumentNullException>())!).ParamName).IsEqualTo("storage");
        await Assert.That(((await Assert.That(() => new AdoSettingsPageService(null!, () => false)).ThrowsExactly<ArgumentNullException>())!).ParamName).IsEqualTo("settings");
        await Assert.That(((await Assert.That(() => new AdoSettingsPageService(service, null!)).ThrowsExactly<ArgumentNullException>())!).ParamName).IsEqualTo("isTokenConfigured");
    }

    /// <summary>
    /// Holds one JSON document in memory, as the configuration storage holds one per owner.
    /// </summary>
    private sealed class Storage(string? json, bool failOnRead = false) : IConfigurationStorage
    {
        internal string? Saved { get; private set; } = json;
        internal int Saves { get; private set; }

        public async ValueTask<JsonElement?> GetValuesAsync(string ownerId, CancellationToken cancellationToken)
        {
            await Assert.That(failOnRead).IsFalse().Because("The settings must remain unread.");
            await Assert.That(ownerId).IsEqualTo(AdoSettingsService.OwnerId);
            if (Saved is null)
            {
                return null;
            }

            using var document = JsonDocument.Parse(Saved);
            return document.RootElement.Clone();
        }

        public async ValueTask SaveValuesAsync(string ownerId, JsonElement values, CancellationToken cancellationToken)
        {
            await Assert.That(ownerId).IsEqualTo(AdoSettingsService.OwnerId);
            Saved = values.GetRawText();
            Saves++;
            return;
        }

        public ValueTask SaveSpecificationsAsync(IReadOnlyCollection<ConfigurationSpec> specifications, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The settings service must not publish specifications.");

        public ValueTask<IReadOnlyList<ConfigurationSpec>> ListSpecificationsAsync(IReadOnlyCollection<string> ownerIds, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The settings service must not list specifications.");
    }
}
