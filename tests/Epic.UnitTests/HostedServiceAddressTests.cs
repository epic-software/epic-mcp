using Epic.Workspace.Contracts;

namespace Epic.UnitTests;

/// <summary>
/// Pins which addresses Workspace accepts for a provider service and for a page within it, without contacting a provider.
/// </summary>
[Property("Requirement", "hosted-commit-verification")]
public sealed class HostedServiceAddressTests
{
    /// <summary>
    /// Only an absolute HTTPS address without credentials, a query or a fragment can name a service or a page of it.
    /// </summary>
    [Test]
    [Arguments("https://github.com/", true)]
    [Arguments("https://dev.azure.com/northwind", true)]
    [Arguments("http://github.com/", false)]
    [Arguments("https://user:secret@github.com/", false)]
    [Arguments("https://github.com/acme?tab=code", false)]
    [Arguments("https://github.com/acme#readme", false)]
    [Arguments("acme/billing", false)]
    public async Task IsCleanHttps_Address_AdmitsOnlyPlainHttps(string address, bool expected)
    {
        // Arrange
        var candidate = new Uri(address, UriKind.RelativeOrAbsolute);

        // Act
        bool actual = HostedServiceAddress.IsCleanHttps(candidate);

        // Assert
        await Assert.That(actual).IsEqualTo(expected);
        await Assert.That(HostedServiceAddress.IsCleanHttps(null)).IsFalse();
    }

    /// <summary>
    /// A provider name stands for the public service of that provider only. A self-hosted service has no canonical address.
    /// </summary>
    [Test]
    [Arguments("GitHub", "https://GitHub.com", "https://github.com/")]
    [Arguments("GitHub", "https://github.com.evil.example/", null)]
    [Arguments("GitHub", "https://github.example/", null)]
    [Arguments("GitHub", "https://github.com:8443/", null)]
    [Arguments("GitHub", "https://user:word@github.com/", null)]
    [Arguments("AzureDevOps", "https://dev.azure.com/Northwind/", "https://dev.azure.com/northwind/")]
    [Arguments("AzureDevOps", "https://Northwind.visualstudio.com", "https://dev.azure.com/northwind/")]
    [Arguments("AzureDevOps", "https://dev.azure.com/", null)]
    [Arguments("AzureDevOps", "https://tfs.example/northwind", null)]
    [Arguments("Other", "https://github.com/", null)]
    public async Task Normalize_Service_IsTheAddressOfItsProviderOrNothing(string provider, string address, string? expected)
    {
        // Act
        Uri? actual = HostedServiceAddress.Normalize(provider, new Uri(address));

        // Assert
        await Assert.That(actual?.AbsoluteUri).IsEqualTo(expected);
    }

    /// <summary>
    /// An endpoint scopes the addresses under its own directory, with or without a trailing slash, and nothing beside it.
    /// </summary>
    [Test]
    [Arguments("https://dev.azure.com/northwind", "https://dev.azure.com/northwind/_git/billing", true)]
    [Arguments("https://dev.azure.com/northwind/", "https://dev.azure.com/northwind/_git/billing", true)]
    [Arguments("https://dev.azure.com/northwind", "https://dev.azure.com/northwind-labs/_git/billing", false)]
    [Arguments("https://dev.azure.com/northwind", "https://dev.azure.com/other/_git/billing", false)]
    [Arguments("https://github.com/", "https://github.com/acme/billing", true)]
    [Arguments("https://github.com/", "https://github.example/acme/billing", false)]
    [Arguments("https://github.com/", "https://github.com/acme/billing?tab=code", false)]
    [Arguments("https://github.com/", "http://github.com/acme/billing", false)]
    [Arguments("http://github.com/", "https://github.com/acme/billing", false)]
    public async Task Contains_Candidate_StaysWithinTheEndpointDirectory(string endpoint, string candidate, bool expected)
    {
        // Arrange

        // Act
        bool actual = HostedServiceAddress.Contains(new Uri(endpoint), new Uri(candidate));

        // Assert
        await Assert.That(actual).IsEqualTo(expected);
    }
}
