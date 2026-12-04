using Epic.Workspace.Contracts;

namespace Epic.UnitTests;

/// <summary>
/// Pins the invariants of <see cref="HostedCommitVerification"/> through caller-owned observations.
/// </summary>
[Property("Requirement", "hosted-commit-verification")]
public sealed class HostedCommitVerificationTests
{
    private static Func<VerifiedHostedCommit, HostedCommitVerification> Sut => HostedCommitVerification.Verified;

    /// <summary>
    /// Covers each published verification status so adding a result requires an explicit source policy.
    /// </summary>
    public static IEnumerable<HostedCommitStatus> Statuses() => Enum.GetValues<HostedCommitStatus>();

    /// <summary>
    /// Each result preserves its status and only successful verification carries the original source.
    /// </summary>
    [Test]
    [MethodDataSource(nameof(Statuses))]
    public async Task Result_PublishedStatus_ExposesSourceOnlyWhenVerified(HostedCommitStatus status)
    {
        // Arrange
        var observation = new VerifiedHostedCommit(new("github", "https://github.com/team", "784"), new("https://github.com/"),
            "a123456789012345678901234567890123456789", CommitUrl: null);
        VerifiedHostedCommit? expected = status == HostedCommitStatus.Verified ? observation : null;

        // Act
        HostedCommitVerification result = status switch
        {
            HostedCommitStatus.Verified => Sut(observation),
            HostedCommitStatus.Unavailable => HostedCommitVerification.Unavailable,
            HostedCommitStatus.IdentityMismatch => HostedCommitVerification.IdentityMismatch,
            _ => throw new InvalidOperationException($"Define the source policy for {status}.")
        };

        // Assert
        await Assert.That(result.Status).IsEqualTo(status);
        await Assert.That(result.Source).IsSameReferenceAs(expected);
    }

    /// <summary>
    /// A success cannot be constructed without a provider observation.
    /// </summary>
    [Test]
    public async Task Verified_SourceIsMissing_RejectsTheSuccessResult()
    {
        // Arrange

        // Act
        Func<HostedCommitVerification> act = () => Sut(null!);

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentNullException>().WithParameterName("source");
    }
}
