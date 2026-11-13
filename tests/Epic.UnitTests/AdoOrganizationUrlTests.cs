using Epic.Connectors.Ado;
using Xunit;

namespace Epic.UnitTests;

/// <summary>
/// Pins the hosts that may receive the Azure DevOps access token.
/// </summary>
public sealed class AdoOrganizationUrlTests
{
    [Theory]
    [InlineData("https://dev.azure.com/contoso")]
    [InlineData("https://DEV.AZURE.COM/contoso/")]
    [InlineData("https://contoso.visualstudio.com")]
    public void TryCreate_AzureDevOpsServicesUrl_ReturnsTrustedUrl(string url)
    {
        var candidate = new Uri(url);

        bool trusted = AdoOrganizationUrl.TryCreate(candidate, out AdoOrganizationUrl? organization);

        Assert.True(trusted);
        Assert.Same(candidate, organization!.Value);
    }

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
    public void TryCreate_UntrustedUrl_ReturnsFalse(string url)
    {
        var candidate = new Uri(url, UriKind.RelativeOrAbsolute);

        bool trusted = AdoOrganizationUrl.TryCreate(candidate, out AdoOrganizationUrl? organization);

        Assert.False(trusted);
        Assert.Null(organization);
    }

    [Fact]
    public void TryCreate_NullUrl_ReturnsFalse()
    {
        bool trusted = AdoOrganizationUrl.TryCreate(null, out AdoOrganizationUrl? organization);

        Assert.False(trusted);
        Assert.Null(organization);
    }
}
