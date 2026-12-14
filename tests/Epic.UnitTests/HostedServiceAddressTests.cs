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
