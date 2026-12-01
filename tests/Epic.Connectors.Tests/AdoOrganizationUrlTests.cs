using Epic.Connectors.Ado.Settings;
using Xunit;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins the hosts that may receive the Azure DevOps access token.
/// </summary>
public sealed class AdoOrganizationUrlTests
{
    /// <summary>
    /// Admits both trusted host forms through public settings and retains the caller-owned URL.
    /// </summary>
    [Theory]
    [InlineData("https://dev.azure.com/contoso")]
    [InlineData("https://DEV.AZURE.COM/contoso/")]
    [InlineData("https://contoso.visualstudio.com")]
    [InlineData("https://dev.azure.com/contoso_team")]
    [InlineData("https://dev.azure.com/contoso%20team")]
    [InlineData("https://contoso.visualstudio.com//")]
    public void Constructor_AzureDevOpsServicesUrl_RetainsConfiguredUrl(string url)
    {
        var candidate = new Uri(url);

        var settings = new AdoSettings(candidate);

        Assert.Same(candidate, settings.OrganizationUrl);
    }

    /// <summary>
    /// Rejects lookalike hosts, a missing or extra path segment, another port and plain HTTP.
    /// </summary>
    [Theory]
    [InlineData("https://untrusted.example/contoso")]
    [InlineData("https://dev.azure.com.evil.test/contoso")]
    [InlineData("https://evilvisualstudio.com")]
    [InlineData("https://visualstudio.com")]
    [InlineData("https://nested.contoso.visualstudio.com")]
    [InlineData("https://dev.azure.com")]
    [InlineData("https://dev.azure.com/contoso/project")]
    [InlineData("https://contoso.visualstudio.com/project")]
    [InlineData("https://dev.azure.com:8443/contoso")]
    [InlineData("http://dev.azure.com/contoso")]
    [InlineData("https://user:password@dev.azure.com/contoso")]
    [InlineData("https://dev.azure.com/contoso?token=value")]
    [InlineData("https://dev.azure.com/contoso#fragment")]
    [InlineData("relative/organization")]
    public void Constructor_UntrustedUrl_RejectsConfiguration(string url)
    {
        var candidate = new Uri(url, UriKind.RelativeOrAbsolute);

        ArgumentException error = Assert.Throws<ArgumentException>(() => new AdoSettings(candidate));

        Assert.Equal("organizationUrl", error.ParamName);
    }

    /// <summary>
    /// Allows an installation to remain unconfigured without admitting an untrusted URL.
    /// </summary>
    [Fact]
    public void Constructor_NullUrl_RemainsUnconfigured()
    {
        var settings = new AdoSettings();

        Assert.Null(settings.OrganizationUrl);
    }
}
