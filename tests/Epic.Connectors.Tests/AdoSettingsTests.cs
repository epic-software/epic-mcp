using Epic.Connectors.Ado.Settings;
using Xunit;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins the two stored Azure DevOps settings: a trusted organization URL and a bounded writing style.
/// </summary>
public sealed class AdoSettingsTests
{
    /// <summary>
    /// Starts empty, stores both values exactly as authored and clears them again.
    /// </summary>
    [Fact]
    public void ConfigureAzureDevOps_PreservesTheOrganizationAndAuthoredWritingStyle()
    {
        var settings = new AdoSettings();
        Assert.Null(settings.AzureDevOpsOrganizationUrl);
        Assert.Equal("", settings.AzureDevOpsCommentWritingStyle);
        var organization = new Uri("https://dev.azure.com/contoso");
        const string style = "Use short sentences.\r\nKeep the original wording.";
        settings.ConfigureAzureDevOps(organization, style);
        Assert.Equal(organization, settings.AzureDevOpsOrganizationUrl);
        Assert.Equal(style, settings.AzureDevOpsCommentWritingStyle);
        settings.ConfigureAzureDevOps(null, "");
        Assert.Null(settings.AzureDevOpsOrganizationUrl);
        Assert.Equal("", settings.AzureDevOpsCommentWritingStyle);
    }

    /// <summary>
    /// Rejects an untrusted organization URL in the constructor and the setter, and leaves the stored pair
    /// untouched.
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
    public void ConfigureAzureDevOps_RejectsInvalidOrganizationUrlsWithoutChangingSettings(string url)
    {
        var original = new Uri("https://dev.azure.com/original");
        var invalid = new Uri(url, UriKind.RelativeOrAbsolute);
        Assert.Throws<ArgumentException>(() => new AdoSettings(invalid));
        var settings = new AdoSettings(original, "Original style");
        Assert.Throws<ArgumentException>(() => settings.ConfigureAzureDevOps(invalid, "Replacement style"));
        Assert.Equal(original, settings.AzureDevOpsOrganizationUrl);
        Assert.Equal("Original style", settings.AzureDevOpsCommentWritingStyle);
    }

    /// <summary>
    /// Caps the writing style at 1000 characters. A rejected or null style changes neither setting.
    /// </summary>
    [Fact]
    public void ConfigureAzureDevOps_Accepts1000CharactersAndRejects1001WithoutPartialChanges()
    {
        var original = new Uri("https://dev.azure.com/original");
        var accepted = new string('a', 1000);
        var rejected = accepted + "b";
        var settings = new AdoSettings(original, accepted);
        Assert.Throws<ArgumentException>(() => new AdoSettings(original, rejected));
        Assert.Throws<ArgumentException>(() => settings.ConfigureAzureDevOps(new("https://dev.azure.com/replacement"), rejected));
        Assert.Equal(original, settings.AzureDevOpsOrganizationUrl);
        Assert.Equal(accepted, settings.AzureDevOpsCommentWritingStyle);
        Assert.Throws<ArgumentNullException>(() => new AdoSettings(original, null!));
        Assert.Throws<ArgumentNullException>(() => settings.ConfigureAzureDevOps(original, null!));
        Assert.Equal(accepted, settings.AzureDevOpsCommentWritingStyle);
    }
}
