using Epic.Reviews.Domain.Flag;
using Xunit;

namespace Epic.Domain.Tests;

/// <summary>
/// Checks the identity and endpoint invariants of <see cref="FlagHostedRepository"/> directly with caller-owned data.
/// </summary>
[Trait("Requirement", "BR-REVIEW-PROVENANCE")]
public sealed class FlagHostedRepositoryTests
{
    /// <summary>
    /// An admitted observation preserves each independently supplied identity field.
    /// </summary>
    [Fact]
    public void Create_CompleteHostedIdentity_RetainsExactFields()
    {
        var endpoint = new Uri("https://dev.azure.com/northwind/");
        var repository = new FlagHostedRepository("ado", "https://dev.azure.com/northwind",
            "20000000-0000-0000-0000-000000000033", endpoint);

        Assert.Equal("ado", repository.Provider);
        Assert.Equal("https://dev.azure.com/northwind", repository.Organization);
        Assert.Equal("20000000-0000-0000-0000-000000000033", repository.NativeRepositoryId);
        Assert.Equal(endpoint, repository.ServiceUrl);
    }

    /// <summary>
    /// Each required identity component has its own admission diagnostic.
    /// </summary>
    [Theory]
    [InlineData("", "owner", "417", "Provider")]
    [InlineData("github", " ", "417", "Organization")]
    [InlineData("github", "owner", "", "NativeRepositoryId")]
    public void Create_IncompleteHostedIdentity_RejectsTheMissingComponent(string provider, string organization, string nativeId, string parameter)
    {
        ArgumentException error = Assert.Throws<ArgumentException>(() =>
            new FlagHostedRepository(provider, organization, nativeId, new("https://github.com/")));

        Assert.Equal(parameter, error.ParamName);
    }

    /// <summary>
    /// A missing provider name reports the identity component the caller must supply.
    /// </summary>
    [Fact]
    public void Create_NullProvider_ReportsTheMissingProvider()
    {
        Assert.Throws<ArgumentNullException>("Provider", () => new FlagHostedRepository(null!, "owner", "417", new("https://github.com/")));
    }

    /// <summary>
    /// Endpoints with ambiguous routing or embedded credentials cannot qualify a historical source.
    /// </summary>
    [Theory]
    [InlineData("owner/repository")]
    [InlineData("http://github.com/")]
    [InlineData("https://user@github.com/")]
    [InlineData("https://github.com/?ref=main")]
    [InlineData("https://github.com/#source")]
    public void Create_UnsafeEndpoint_RejectsTheServiceUrl(string address)
    {
        var endpoint = new Uri(address, UriKind.RelativeOrAbsolute);

        ArgumentException error = Assert.Throws<ArgumentException>(() => new FlagHostedRepository("github", "owner", "417", endpoint));

        Assert.Contains("HTTPS service endpoint", error.Message, StringComparison.Ordinal);
        Assert.Equal("serviceUrl", error.ParamName);
    }

    /// <summary>
    /// A missing endpoint is distinct from a supplied but inadmissible URI.
    /// </summary>
    [Fact]
    public void Create_NullEndpoint_ReportsTheMissingServiceUrl()
    {
        Assert.Throws<ArgumentNullException>("serviceUrl", () => new FlagHostedRepository("github", "owner", "417", null!));
    }
}
