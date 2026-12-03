using Epic.Reviews.Domain.Flag;

namespace Epic.Domain.Tests;

/// <summary>
/// Checks the identity and endpoint invariants of <see cref="FlagHostedRepository"/> directly with caller-owned data.
/// </summary>
[Property("Requirement", "BR-REVIEW-PROVENANCE")]
public sealed class FlagHostedRepositoryTests
{
    private static Func<string, string, string, Uri, FlagHostedRepository> Sut => (provider, organization, id, url) => new(provider, organization, id, url);

    /// <summary>
    /// An admitted observation preserves each independently supplied identity field.
    /// </summary>
    [Test]
    public async Task Create_CompleteHostedIdentity_RetainsExactFields()
    {
        // Arrange
        var endpoint = new Uri("https://dev.azure.com/northwind/");

        // Act
        FlagHostedRepository repository = Sut("ado", "https://dev.azure.com/northwind",
            "20000000-0000-0000-0000-000000000033", endpoint);

        // Assert
        await Assert.That(repository.Provider).IsEqualTo("ado");
        await Assert.That(repository.Organization).IsEqualTo("https://dev.azure.com/northwind");
        await Assert.That(repository.NativeRepositoryId).IsEqualTo("20000000-0000-0000-0000-000000000033");
        await Assert.That(repository.ServiceUrl).IsEqualTo(endpoint);
    }

    /// <summary>
    /// Each required identity component has its own admission diagnostic.
    /// </summary>
    [Test]
    [Arguments("", "owner", "417", "Provider")]
    [Arguments("github", " ", "417", "Organization")]
    [Arguments("github", "owner", "", "NativeRepositoryId")]
    public async Task Create_IncompleteHostedIdentity_RejectsTheMissingComponent(string provider, string organization, string nativeId, string parameter)
    {
        // Arrange

        // Act
        Func<FlagHostedRepository> act = () =>
            Sut(provider, organization, nativeId, new("https://github.com/"));

        // Assert
        ArgumentException error = (await Assert.That(act).ThrowsExactly<ArgumentException>())!;

        await Assert.That(error.ParamName).IsEqualTo(parameter);
    }

    /// <summary>
    /// A missing provider name reports the identity component the caller must supply.
    /// </summary>
    [Test]
    public async Task Create_NullProvider_ReportsTheMissingProvider()
    {
        // Arrange

        // Act
        Func<FlagHostedRepository> act = () => Sut(null!, "owner", "417", new("https://github.com/"));

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentNullException>().WithParameterName("Provider");
    }

    /// <summary>
    /// Endpoints with ambiguous routing or embedded credentials cannot qualify a historical source.
    /// </summary>
    [Test]
    [Arguments("owner/repository")]
    [Arguments("http://github.com/")]
    [Arguments("https://user@github.com/")]
    [Arguments("https://github.com/?ref=main")]
    [Arguments("https://github.com/#source")]
    public async Task Create_UnsafeEndpoint_RejectsTheServiceUrl(string address)
    {
        // Arrange
        var endpoint = new Uri(address, UriKind.RelativeOrAbsolute);

        // Act
        Func<FlagHostedRepository> act = () => Sut("github", "owner", "417", endpoint);

        // Assert
        ArgumentException error = (await Assert.That(act).ThrowsExactly<ArgumentException>())!;

        await Assert.That(error.Message).Contains("HTTPS service endpoint", StringComparison.Ordinal);
        await Assert.That(error.ParamName).IsEqualTo("serviceUrl");
    }

    /// <summary>
    /// A missing endpoint is distinct from a supplied but inadmissible URI.
    /// </summary>
    [Test]
    public async Task Create_NullEndpoint_ReportsTheMissingServiceUrl()
    {
        // Arrange

        // Act
        Func<FlagHostedRepository> act = () => Sut("github", "owner", "417", null!);

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentNullException>().WithParameterName("serviceUrl");
    }
}
