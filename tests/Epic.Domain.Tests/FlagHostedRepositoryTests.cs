using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Flag;

namespace Epic.Domain.Tests;

/// <summary>
/// Checks the identity and endpoint invariants of <see cref="FlagHostedRepository"/> directly with caller-owned data.
/// </summary>
[Property("Requirement", "BR-REVIEW-PROVENANCE")]
public sealed class FlagHostedRepositoryTests
{
    /// <summary>
    /// An admitted observation preserves each independently supplied identity field.
    /// </summary>
    [Test]
    public async Task Create_CompleteHostedIdentity_RetainsExactFields()
    {
        var endpoint = new Uri("https://dev.azure.com/northwind/");
        var repository = new FlagHostedRepository("ado", "https://dev.azure.com/northwind",
            "20000000-0000-0000-0000-000000000033", endpoint, CommitUrl: null);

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
        ReviewRuleException error = (await Assert.That(() =>
            new FlagHostedRepository(provider, organization, nativeId, new("https://github.com/"), CommitUrl: null)).ThrowsExactly<ReviewRuleException>())!;

        await Assert.That(error.Member).IsEqualTo(parameter);
    }

    /// <summary>
    /// A missing provider name reports the identity component the caller must supply.
    /// </summary>
    [Test]
    public async Task Create_NullProvider_ReportsTheMissingProvider()
    {
        ReviewRuleException error = (await Assert.That(() =>
            new FlagHostedRepository(null!, "owner", "417", new("https://github.com/"), CommitUrl: null)).ThrowsExactly<ReviewRuleException>())!;

        await Assert.That(error.Member).IsEqualTo("Provider");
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
        var endpoint = new Uri(address, UriKind.RelativeOrAbsolute);

        ReviewRuleException error = (await Assert.That(() => new FlagHostedRepository("github", "owner", "417", endpoint, CommitUrl: null)).ThrowsExactly<ReviewRuleException>())!;

        await Assert.That(error.Message).Contains("HTTPS service endpoint", StringComparison.Ordinal);
        await Assert.That(error.Member).IsEqualTo("serviceUrl");
    }

    /// <summary>
    /// A service endpoint without a trailing slash still excludes a sibling organization.
    /// </summary>
    [Test]
    [Arguments("https://dev.azure.com/northwind")]
    [Arguments("https://dev.azure.com/northwind/")]
    public async Task Create_CommitUrlUsesAnotherOrganization_RejectsTheLink(string endpoint)
    {
        var serviceUrl = new Uri(endpoint);
        var browserUrl = new Uri("https://dev.azure.com/northwind-east/Sales/_git/Billing/commit/a123456789012345678901234567890123456789");

        ReviewRuleException error = (await Assert.That(() =>
            new FlagHostedRepository("ado", "northwind", "417", serviceUrl, browserUrl)).ThrowsExactly<ReviewRuleException>())!;

        await Assert.That(error.Member).IsEqualTo("commitUrl");
    }

    /// <summary>
    /// A service endpoint without a trailing slash accepts a commit within its organization.
    /// </summary>
    [Test]
    public async Task Create_CommitUrlWithinServicePath_RetainsTheLink()
    {
        var endpoint = new Uri("https://dev.azure.com/northwind");
        var browserUrl = new Uri("https://dev.azure.com/northwind/Sales/_git/Billing/commit/a123456789012345678901234567890123456789");

        var repository = new FlagHostedRepository("ado", "northwind", "417", endpoint, browserUrl);

        await Assert.That(repository.CommitUrl).IsEqualTo(browserUrl);
        await Assert.That(repository.ServiceUrl).IsEqualTo(endpoint);
    }

    /// <summary>
    /// A missing endpoint is distinct from a supplied but inadmissible URI.
    /// </summary>
    [Test]
    public async Task Create_NullEndpoint_ReportsTheMissingServiceUrl()
    {
        await Assert.That(() => new FlagHostedRepository("github", "owner", "417", null!, CommitUrl: null)).ThrowsExactly<ArgumentNullException>().WithParameterName("serviceUrl");
    }
}
