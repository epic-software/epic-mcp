using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;

namespace Epic.UnitTests;

/// <summary>
/// Pins how the reference of a pull request is written and read back, the one format both connectors share.
/// </summary>
[Property("Requirement", "reviews-owned-contracts")]
public sealed class PullRequestLocatorTests
{
    private static Func<string, PullRequestLocatorDto> Sut => reference => new PullRequestLocatorDto(s_repository, reference);

    private static readonly ProviderRepositoryDto s_repository = new("github", "https://github.com/team", "123");

    /// <summary>
    /// Reads a positive number that fits in 32 bits, with or without leading zeros.
    /// </summary>
    [Test]
    [Arguments("number:42", 42)]
    [Arguments("number:00042", 42)]
    [Arguments("number:2147483647", int.MaxValue)]
    public async Task TryGetNumber_ReadsAPositiveNumber(string reference, int expected)
    {
        // Arrange
        PullRequestLocatorDto locator = Sut(reference);

        // Act
        var actual = locator.TryGetNumber(out int number);

        // Assert
        await Assert.That(actual).IsTrue();
        await Assert.That(number).IsEqualTo(expected);
    }

    /// <summary>
    /// Refuses a missing reference, another kind of reference and a number that is zero, signed, too large or
    /// surrounded by other text, and answers with zero.
    /// </summary>
    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("number:")]
    [Arguments("number:0")]
    [Arguments("number:-1")]
    [Arguments("number:+1")]
    [Arguments("number:2147483648")]
    [Arguments("number: 42")]
    [Arguments("number:42 ")]
    [Arguments("Number:42")]
    [Arguments("external:42")]
    public async Task TryGetNumber_RefusesEveryOtherReference(string? reference)
    {
        // Arrange
        var locator = new PullRequestLocatorDto(s_repository, reference!);

        // Act
        var actual = locator.TryGetNumber(out int number);

        // Assert
        await Assert.That(actual).IsFalse();
        await Assert.That(number).IsEqualTo(0);
    }

    /// <summary>
    /// Writes a number reference that reads back, that a snapshot of the same pull request also reports, and
    /// that an external reference never produces.
    /// </summary>
    [Test]
    public async Task FormatNumber_WritesTheReferenceThatSnapshotsReportAndLocatorsRead()
    {
        // Arrange
        var numbered = new PullRequestSnapshotDto(s_repository, 42, null, null, null, null, null, null, null, null, null, null, null, DateTimeOffset.UnixEpoch);
        var external = new PullRequestSnapshotDto(s_repository, null, "42", null, null, null, null, null, null, null, null, null, null, DateTimeOffset.UnixEpoch);

        // Act
        var actual = PullRequestLocatorDto.FormatNumber(42);

        // Assert
        await Assert.That(actual).IsEqualTo("number:42");
        await Assert.That(numbered.Reference).IsEqualTo(PullRequestLocatorDto.FormatNumber(42));
        await Assert.That(numbered.Identity.TryGetNumber(out int number)).IsTrue();
        await Assert.That(number).IsEqualTo(42);
        await Assert.That(external.Reference).IsEqualTo(PullRequestLocatorDto.FormatExternal("42"));
        await Assert.That(external.Identity.TryGetNumber(out _)).IsFalse();
    }
}
