using System.Text.Json;
using Epic.Configuration;
using Epic.Connectors.Ado.Settings;
using Xunit;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins the two stored Azure DevOps settings (a trusted organization URL and a bounded writing style), how they
/// are stored and what their settings page shows.
/// </summary>
public sealed class AdoSettingsTests
{
    private const string Token = "secret-token-value";

    /// <summary>
    /// Starts empty and keeps both values exactly as authored.
    /// </summary>
    [Fact]
    public void Constructor_PreservesTheOrganizationAndAuthoredWritingStyle()
    {
        var unconfigured = new AdoSettings();
        Assert.Null(unconfigured.OrganizationUrl);
        Assert.Equal("", unconfigured.CommentWritingStyle);

        var organization = new Uri("https://dev.azure.com/contoso");
        const string style = "Use short sentences.\r\nKeep the original wording.";
        var settings = new AdoSettings(organization, style);

        Assert.Same(organization, settings.OrganizationUrl);
        Assert.Equal(style, settings.CommentWritingStyle);
    }

    /// <summary>
    /// Compares settings by their values.
    /// </summary>
    [Fact]
    public void Settings_WithTheSameValues_AreEqual()
    {
        var first = new AdoSettings(new Uri("https://dev.azure.com/contoso"), "Style");
        var second = new AdoSettings(new Uri("https://dev.azure.com/contoso"), "Style");

        Assert.Equal(first, second);
        Assert.NotEqual(first, new AdoSettings(new Uri("https://dev.azure.com/contoso"), "Other style"));
    }

    /// <summary>
    /// Rejects an organization URL that is not on Azure DevOps Services, and names the argument.
    /// </summary>
    [Theory]
    [InlineData("relative/organization")]
    [InlineData("http://dev.azure.com/contoso")]
    [InlineData("https://user:password@dev.azure.com/contoso")]
    [InlineData("https://dev.azure.com/contoso?token=value")]
    [InlineData("https://dev.azure.com/contoso#fragment")]
    [InlineData("https://dev.azure.com:8443/contoso")]
    [InlineData("https://dev.azure.com.evil.test/contoso")]
    [InlineData("https://untrusted.example/contoso")]
    public void Constructor_RejectsInvalidOrganizationUrls(string url)
    {
        var invalid = new Uri(url, UriKind.RelativeOrAbsolute);

        ArgumentException error = Assert.Throws<ArgumentException>(() => new AdoSettings(invalid, "Style"));

        Assert.Equal("organizationUrl", error.ParamName);
    }

    /// <summary>
    /// Caps the writing style at 1000 characters and rejects a missing one.
    /// </summary>
    [Fact]
    public void Constructor_Accepts1000CharactersAndRejects1001()
    {
        var organization = new Uri("https://dev.azure.com/original");
        string accepted = new('a', AdoSettings.MaximumCommentWritingStyleLength);

        Assert.Equal(accepted, new AdoSettings(organization, accepted).CommentWritingStyle);
        ArgumentException error = Assert.Throws<ArgumentException>(() => new AdoSettings(organization, accepted + "b"));
        Assert.Equal("commentWritingStyle", error.ParamName);
        Assert.Contains("1000", error.Message, StringComparison.Ordinal);
        Assert.Throws<ArgumentNullException>(() => new AdoSettings(organization, null!));
    }

    /// <summary>
    /// Reads a stored document that this version cannot use as not configured, value by value, instead of
    /// failing. Every Azure DevOps operation reads the settings first.
    /// </summary>
    [Theory]
    [InlineData("{}", null, "")]
    [InlineData("\"text\"", null, "")]
    [InlineData("[]", null, "")]
    [InlineData("{\"azureDevOpsOrganizationUrl\":5,\"azureDevOpsCommentWritingStyle\":\"Style\"}", null, "Style")]
    [InlineData("{\"azureDevOpsOrganizationUrl\":\"not a url\",\"azureDevOpsCommentWritingStyle\":\"Style\"}", null, "Style")]
    [InlineData("{\"azureDevOpsOrganizationUrl\":null,\"azureDevOpsCommentWritingStyle\":\"Style\"}", null, "Style")]
    [InlineData("{\"azureDevOpsOrganizationUrl\":\"https://dev.azure.com/contoso\"}", "https://dev.azure.com/contoso", "")]
    [InlineData("{\"azureDevOpsOrganizationUrl\":\"https://dev.azure.com/contoso\",\"azureDevOpsCommentWritingStyle\":7}", "https://dev.azure.com/contoso", "")]
    public async Task GetSettingsAsync_StoredDocumentThatCannotBeRead_CountsAsNotConfigured(string stored, string? organization, string style)
    {
        var service = new AdoSettingsService(new Storage(stored));

        AdoSettings settings = await service.GetSettingsAsync(CancellationToken.None);

        Assert.Equal(organization, settings.OrganizationUrl?.AbsoluteUri);
        Assert.Equal(style, settings.CommentWritingStyle);
    }

    /// <summary>
    /// Reads no document at all as not configured.
    /// </summary>
    [Fact]
    public async Task GetSettingsAsync_NothingStored_IsNotConfigured()
    {
        AdoSettings settings = await new AdoSettingsService(new Storage(null)).GetSettingsAsync(CancellationToken.None);

        Assert.Equal(new AdoSettings(), settings);
    }

    /// <summary>
    /// Drops a stored writing style that is longer than the limit, instead of failing the read.
    /// </summary>
    [Fact]
    public async Task GetSettingsAsync_StoredWritingStyleBeyondTheLimit_CountsAsEmpty()
    {
        string stored = JsonSerializer.Serialize(new
        {
            azureDevOpsOrganizationUrl = "https://dev.azure.com/contoso",
            azureDevOpsCommentWritingStyle = new string('x', AdoSettings.MaximumCommentWritingStyleLength + 1)
        });

        AdoSettings settings = await new AdoSettingsService(new Storage(stored)).GetSettingsAsync(CancellationToken.None);

        Assert.Equal(new Uri("https://dev.azure.com/contoso"), settings.OrganizationUrl);
        Assert.Equal("", settings.CommentWritingStyle);
    }

    /// <summary>
    /// Saves both values under their stored names and under the connector's owner id.
    /// </summary>
    [Fact]
    public async Task SaveSettingsAsync_StoresBothValuesUnderTheirStoredNames()
    {
        var storage = new Storage(null);
        var service = new AdoSettingsService(storage);

        AdoSettings saved = await service.SaveSettingsAsync(new Uri("https://dev.azure.com/contoso"), "Style", CancellationToken.None);

        Assert.Equal(new AdoSettings(new Uri("https://dev.azure.com/contoso"), "Style"), saved);
        Assert.Equal("{\"azureDevOpsOrganizationUrl\":\"https://dev.azure.com/contoso\",\"azureDevOpsCommentWritingStyle\":\"Style\"}", storage.Saved);
        Assert.Equal(saved, await service.GetSettingsAsync(CancellationToken.None));
    }

    /// <summary>
    /// Stores a cleared organization as null, and saves nothing when a value is refused.
    /// </summary>
    [Fact]
    public async Task SaveSettingsAsync_ClearsTheOrganizationAndSavesNothingThatIsRefused()
    {
        var storage = new Storage(null);
        var service = new AdoSettingsService(storage);

        await service.SaveSettingsAsync(null, "", CancellationToken.None);
        Assert.Equal("{\"azureDevOpsOrganizationUrl\":null,\"azureDevOpsCommentWritingStyle\":\"\"}", storage.Saved);

        await Assert.ThrowsAsync<ArgumentException>(async () =>
            await service.SaveSettingsAsync(new Uri("https://untrusted.example/contoso"), "Style", CancellationToken.None));
        Assert.Equal(1, storage.Saves);
    }

    /// <summary>
    /// Describes the page with its three fields under the connector's owner id, without reading settings or
    /// the token.
    /// </summary>
    [Fact]
    public void Page_DescribesItsFieldsWithoutReadingSettingsOrTheToken()
    {
        var page = new AdoSettingsPageService(new AdoSettingsService(new Storage(null, failOnRead: true)),
            () => throw new InvalidOperationException("The token must remain unread."));

        ConfigurationSpec spec = page.DescribePage();

        Assert.Equal(AdoSettingsService.OwnerId, spec.Id);
        Assert.Equal(new[] { "azureDevOpsOrganizationUrl", "azureDevOpsCommentWritingStyle", "azureDevOpsPatConfigured" },
            spec.Fields.Select(field => field.Id));
        Assert.Equal(AdoSettings.MaximumCommentWritingStyleLength, spec.Fields[1].MaximumLength);
        Assert.True(spec.Fields[2].ReadOnly);
    }

    /// <summary>
    /// Shows whether a token is configured, and never the token itself.
    /// </summary>
    [Theory]
    [InlineData(Token, true)]
    [InlineData(" ", false)]
    [InlineData(null, false)]
    public async Task Page_ShowsThatATokenIsConfiguredAndNeverTheToken(string? token, bool configured)
    {
        var page = new AdoSettingsPageService(
            new AdoSettingsService(new Storage("{\"azureDevOpsOrganizationUrl\":\"https://dev.azure.com/contoso\",\"azureDevOpsCommentWritingStyle\":\"Style\"}")),
            () => token);

        JsonElement values = await page.GetValuesAsync(CancellationToken.None);

        Assert.Equal("https://dev.azure.com/contoso", values.GetProperty("azureDevOpsOrganizationUrl").GetString());
        Assert.Equal("Style", values.GetProperty("azureDevOpsCommentWritingStyle").GetString());
        Assert.Equal(configured, values.GetProperty("azureDevOpsPatConfigured").GetBoolean());
        Assert.DoesNotContain(Token, values.GetRawText(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Saves the values of the page, reads an empty organization field as no organization and trims the URL.
    /// </summary>
    [Theory]
    [InlineData("{\"azureDevOpsOrganizationUrl\":\" https://dev.azure.com/contoso \",\"azureDevOpsCommentWritingStyle\":\"Style\"}", "https://dev.azure.com/contoso")]
    [InlineData("{\"azureDevOpsOrganizationUrl\":\"\",\"azureDevOpsCommentWritingStyle\":\"Style\"}", null)]
    [InlineData("{\"azureDevOpsOrganizationUrl\":null,\"azureDevOpsCommentWritingStyle\":\"Style\"}", null)]
    public async Task Page_SavesItsValues(string submitted, string? organization)
    {
        var storage = new Storage(null);
        var page = new AdoSettingsPageService(new AdoSettingsService(storage), () => null);
        using var document = JsonDocument.Parse(submitted);

        JsonElement values = await page.SaveValuesAsync(document.RootElement, CancellationToken.None);

        Assert.Equal(organization, values.GetProperty("azureDevOpsOrganizationUrl").GetString());
        Assert.Equal("Style", values.GetProperty("azureDevOpsCommentWritingStyle").GetString());
        Assert.Equal(1, storage.Saves);
    }

    /// <summary>
    /// Refuses values of the page that lack a field, have the wrong type or name no usable organization, and
    /// saves nothing. The page's own sentences reach the user as they are, without a parameter name.
    /// </summary>
    [Theory]
    [InlineData("[]", "Provide an organization URL and a comment writing style.")]
    [InlineData("{\"azureDevOpsCommentWritingStyle\":\"Style\"}", "Provide an organization URL and a comment writing style.")]
    [InlineData("{\"azureDevOpsOrganizationUrl\":5,\"azureDevOpsCommentWritingStyle\":\"Style\"}", "Provide an organization URL and a comment writing style.")]
    [InlineData("{\"azureDevOpsOrganizationUrl\":null}", "Provide an organization URL and a comment writing style.")]
    [InlineData("{\"azureDevOpsOrganizationUrl\":null,\"azureDevOpsCommentWritingStyle\":5}", "Provide an organization URL and a comment writing style.")]
    [InlineData("{\"azureDevOpsOrganizationUrl\":\"relative/organization\",\"azureDevOpsCommentWritingStyle\":\"Style\"}", "Use an absolute HTTPS organization URL.")]
    public async Task Page_RefusesValuesItCannotSave(string submitted, string message)
    {
        var storage = new Storage(null);
        var page = new AdoSettingsPageService(new AdoSettingsService(storage), () => null);
        using var document = JsonDocument.Parse(submitted);

        ArgumentException error = await Assert.ThrowsAsync<ArgumentException>(async () =>
            await page.SaveValuesAsync(document.RootElement, CancellationToken.None));

        Assert.Equal(message, error.Message);
        Assert.Equal(0, storage.Saves);
    }

    /// <summary>
    /// Refuses an organization of the page that is no Azure DevOps Services address, in the words of the
    /// settings, and saves nothing.
    /// </summary>
    [Fact]
    public async Task Page_RefusesAnOrganizationThatIsNotOnAzureDevOps()
    {
        var storage = new Storage(null);
        var page = new AdoSettingsPageService(new AdoSettingsService(storage), () => null);
        using var document = JsonDocument.Parse(
            "{\"azureDevOpsOrganizationUrl\":\"https://untrusted.example/contoso\",\"azureDevOpsCommentWritingStyle\":\"Style\"}");

        ArgumentException error = await Assert.ThrowsAsync<ArgumentException>(async () =>
            await page.SaveValuesAsync(document.RootElement, CancellationToken.None));

        Assert.StartsWith("Use https://dev.azure.com/{organization} or https://{organization}.visualstudio.com.", error.Message, StringComparison.Ordinal);
        Assert.Equal(0, storage.Saves);
    }

    /// <summary>
    /// Names the missing dependency when a settings service or page is built without it.
    /// </summary>
    [Fact]
    public void Constructors_RejectMissingDependencies()
    {
        var service = new AdoSettingsService(new Storage(null));

        Assert.Equal("storage", Assert.Throws<ArgumentNullException>(() => new AdoSettingsService(null!)).ParamName);
        Assert.Equal("settings", Assert.Throws<ArgumentNullException>(() => new AdoSettingsPageService(null!, () => null)).ParamName);
        Assert.Equal("readToken", Assert.Throws<ArgumentNullException>(() => new AdoSettingsPageService(service, null!)).ParamName);
    }

    /// <summary>
    /// Holds one JSON document in memory, as the configuration storage holds one per owner.
    /// </summary>
    private sealed class Storage(string? json, bool failOnRead = false) : IConfigurationStorage
    {
        internal string? Saved { get; private set; } = json;
        internal int Saves { get; private set; }

        public ValueTask<JsonElement?> GetValuesAsync(string ownerId, CancellationToken cancellationToken)
        {
            Assert.False(failOnRead, "The settings must remain unread.");
            Assert.Equal(AdoSettingsService.OwnerId, ownerId);
            if (Saved is null)
            {
                return ValueTask.FromResult<JsonElement?>(null);
            }

            using var document = JsonDocument.Parse(Saved);
            return ValueTask.FromResult<JsonElement?>(document.RootElement.Clone());
        }

        public ValueTask SaveValuesAsync(string ownerId, JsonElement values, CancellationToken cancellationToken)
        {
            Assert.Equal(AdoSettingsService.OwnerId, ownerId);
            Saved = values.GetRawText();
            Saves++;
            return ValueTask.CompletedTask;
        }

        public ValueTask SaveSpecificationsAsync(IReadOnlyCollection<ConfigurationSpec> specifications, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The settings service must not publish specifications.");

        public ValueTask<IReadOnlyList<ConfigurationSpec>> ListSpecificationsAsync(IReadOnlyCollection<string> ownerIds, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The settings service must not list specifications.");
    }
}
