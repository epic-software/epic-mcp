using Epic.Configuration;
using Xunit;

namespace Epic.Domain.Tests;

public sealed class SettingsTests
{
    [Fact]
    public void ConfigureAzureDevOps_PreservesTheOrganizationAndAuthoredWritingStyle()
    {
        var settings = new AzureDevOpsSettings();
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

    [Theory]
    [InlineData("relative/organization")]
    [InlineData("http://dev.azure.com/contoso")]
    [InlineData("https://user:password@dev.azure.com/contoso")]
    [InlineData("https://dev.azure.com/contoso?token=value")]
    [InlineData("https://dev.azure.com/contoso#fragment")]
    public void ConfigureAzureDevOps_RejectsInvalidOrganizationUrlsWithoutChangingSettings(string url)
    {
        var original = new Uri("https://dev.azure.com/original");
        var invalid = new Uri(url, UriKind.RelativeOrAbsolute);
        Assert.Throws<ArgumentException>(() => new AzureDevOpsSettings(invalid));
        var settings = new AzureDevOpsSettings(original, "Original style");
        Assert.Throws<ArgumentException>(() => settings.ConfigureAzureDevOps(invalid, "Replacement style"));
        Assert.Equal(original, settings.AzureDevOpsOrganizationUrl);
        Assert.Equal("Original style", settings.AzureDevOpsCommentWritingStyle);
    }

    [Fact]
    public void ConfigureAzureDevOps_Accepts1000CharactersAndRejects1001WithoutPartialChanges()
    {
        var original = new Uri("https://dev.azure.com/original");
        var accepted = new string('a', 1000);
        var rejected = accepted + "b";
        var settings = new AzureDevOpsSettings(original, accepted);
        Assert.Throws<ArgumentException>(() => new AzureDevOpsSettings(original, rejected));
        Assert.Throws<ArgumentException>(() => settings.ConfigureAzureDevOps(new("https://dev.azure.com/replacement"), rejected));
        Assert.Equal(original, settings.AzureDevOpsOrganizationUrl);
        Assert.Equal(accepted, settings.AzureDevOpsCommentWritingStyle);
        Assert.Throws<ArgumentNullException>(() => new AzureDevOpsSettings(original, null!));
        Assert.Throws<ArgumentNullException>(() => settings.ConfigureAzureDevOps(original, null!));
        Assert.Equal(accepted, settings.AzureDevOpsCommentWritingStyle);
    }
}
