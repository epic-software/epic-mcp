using Epic.Connectors.Ado.Settings;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins the hosts that may receive the Azure DevOps access token.
/// </summary>
public sealed class AdoOrganizationUrlTests
{
    private static Func<Uri, AdoSettings> Sut => uri => new AdoSettings(uri);

    /// <summary>
    /// Admits both trusted host forms through public settings and retains the caller-owned URL.
    /// </summary>
    [Test]
    [Arguments("https://dev.azure.com/contoso")]
    [Arguments("https://DEV.AZURE.COM/contoso/")]
    [Arguments("https://contoso.visualstudio.com")]
    [Arguments("https://dev.azure.com/contoso_team")]
    [Arguments("https://dev.azure.com/contoso%20team")]
    [Arguments("https://contoso.visualstudio.com//")]
    public async Task Constructor_AzureDevOpsServicesUrl_RetainsConfiguredUrl(string url)
    {
        // Arrange
        var candidate = new Uri(url);

        // Act
        AdoSettings settings = Sut(candidate);

        // Assert
        await Assert.That(settings.OrganizationUrl).IsSameReferenceAs(candidate);
    }

    /// <summary>
    /// Rejects lookalike hosts, a missing or extra path segment, another port and plain HTTP.
    /// </summary>
    [Test]
    [Arguments("https://untrusted.example/contoso")]
    [Arguments("https://dev.azure.com.evil.test/contoso")]
    [Arguments("https://evilvisualstudio.com")]
    [Arguments("https://visualstudio.com")]
    [Arguments("https://nested.contoso.visualstudio.com")]
    [Arguments("https://dev.azure.com")]
    [Arguments("https://dev.azure.com/contoso/project")]
    [Arguments("https://contoso.visualstudio.com/project")]
    [Arguments("https://dev.azure.com:8443/contoso")]
    [Arguments("http://dev.azure.com/contoso")]
    [Arguments("https://user:password@dev.azure.com/contoso")]
    [Arguments("https://dev.azure.com/contoso?token=value")]
    [Arguments("https://dev.azure.com/contoso#fragment")]
    [Arguments("relative/organization")]
    public async Task Constructor_UntrustedUrl_RejectsConfiguration(string url)
    {
        // Arrange
        var candidate = new Uri(url, UriKind.RelativeOrAbsolute);

        // Act
        Func<AdoSettings> act = () => Sut(candidate);

        // Assert
        ArgumentException error = (await Assert.That(act).ThrowsExactly<ArgumentException>())!;

        await Assert.That(error.ParamName).IsEqualTo("organizationUrl");
    }

    /// <summary>
    /// Allows an installation to remain unconfigured without admitting an untrusted URL.
    /// </summary>
    [Test]
    public async Task Constructor_NullUrl_RemainsUnconfigured()
    {
        // Arrange

        // Act
        var settings = new AdoSettings();

        // Assert
        await Assert.That(settings.OrganizationUrl).IsNull();
    }
}
