using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;
using Xunit;

namespace Epic.UnitTests;

/// <summary>
/// Pins how the reference of a pull request is written and read back, the one format both connectors share.
/// </summary>
[Trait("Requirement", "reviews-owned-contracts")]
public sealed class PullRequestLocatorTests
{
    private static readonly ProviderRepositoryDto s_repository = new("github", "https://github.com/team", "123");

    /// <summary>
    /// Reads a positive number that fits in 32 bits, with or without leading zeros.
    /// </summary>
    [Theory]
    [InlineData("number:42", 42)]
    [InlineData("number:00042", 42)]
    [InlineData("number:2147483647", int.MaxValue)]
    public void TryGetNumber_ReadsAPositiveNumber(string reference, int expected)
    {
        var locator = new PullRequestLocatorDto(s_repository, reference);

        Assert.True(locator.TryGetNumber(out int number));
        Assert.Equal(expected, number);
    }

    /// <summary>
    /// Refuses a missing reference, another kind of reference and a number that is zero, signed, too large or
    /// surrounded by other text, and answers with zero.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("number:")]
    [InlineData("number:0")]
    [InlineData("number:-1")]
    [InlineData("number:+1")]
    [InlineData("number:2147483648")]
    [InlineData("number: 42")]
    [InlineData("number:42 ")]
    [InlineData("Number:42")]
    [InlineData("external:42")]
    public void TryGetNumber_RefusesEveryOtherReference(string? reference)
    {
        var locator = new PullRequestLocatorDto(s_repository, reference!);

        Assert.False(locator.TryGetNumber(out int number));
        Assert.Equal(0, number);
    }

    /// <summary>
    /// Writes a number reference that reads back, that a snapshot of the same pull request also reports, and
    /// that an external reference never produces.
    /// </summary>
    [Fact]
    public void FormatNumber_WritesTheReferenceThatSnapshotsReportAndLocatorsRead()
    {
        var numbered = new PullRequestSnapshotDto(s_repository, 42, null, null, null, null, null, null, null, null, null, null, null, DateTimeOffset.UnixEpoch);
        var external = new PullRequestSnapshotDto(s_repository, null, "42", null, null, null, null, null, null, null, null, null, null, DateTimeOffset.UnixEpoch);

        Assert.Equal("number:42", PullRequestLocatorDto.FormatNumber(42));
        Assert.Equal(PullRequestLocatorDto.FormatNumber(42), numbered.Reference);
        Assert.True(numbered.Identity.TryGetNumber(out int number));
        Assert.Equal(42, number);
        Assert.Equal(PullRequestLocatorDto.FormatExternal("42"), external.Reference);
        Assert.False(external.Identity.TryGetNumber(out _));
    }
}
