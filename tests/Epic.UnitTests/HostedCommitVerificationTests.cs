using Epic.Workspace.Contracts;
using Xunit;

namespace Epic.UnitTests;

/// <summary>
/// Pins the invariants of <see cref="HostedCommitVerification"/> through caller-owned observations.
/// </summary>
[Trait("Requirement", "hosted-commit-verification")]
public sealed class HostedCommitVerificationTests
{
    /// <summary>
    /// Covers each published verification status so adding a result requires an explicit source policy.
    /// </summary>
    public static TheoryData<HostedCommitStatus> Statuses => new(Enum.GetValues<HostedCommitStatus>());

    /// <summary>
    /// Each result preserves its status and only successful verification carries the original source.
    /// </summary>
    [Theory]
    [MemberData(nameof(Statuses))]
    public void Result_PublishedStatus_ExposesSourceOnlyWhenVerified(HostedCommitStatus status)
    {
        var observation = new VerifiedHostedCommit(new("github", "https://github.com/team", "784"), new("https://github.com/"),
            "a123456789012345678901234567890123456789", CommitUrl: null);
        VerifiedHostedCommit? expected = status == HostedCommitStatus.Verified ? observation : null;

        HostedCommitVerification result = status switch
        {
            HostedCommitStatus.Verified => HostedCommitVerification.Verified(observation),
            HostedCommitStatus.Unavailable => HostedCommitVerification.Unavailable,
            HostedCommitStatus.IdentityMismatch => HostedCommitVerification.IdentityMismatch,
            _ => throw new InvalidOperationException($"Define the source policy for {status}.")
        };

        Assert.Equal(status, result.Status);
        Assert.Same(expected, result.Source);
    }

    /// <summary>
    /// A success cannot be constructed without a provider observation.
    /// </summary>
    [Fact]
    public void Verified_SourceIsMissing_RejectsTheSuccessResult()
    {
        Assert.Throws<ArgumentNullException>("source", () => HostedCommitVerification.Verified(null!));
    }
}
