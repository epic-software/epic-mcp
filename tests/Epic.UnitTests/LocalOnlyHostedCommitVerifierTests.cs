using Epic.Reviews;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Xunit;

namespace Epic.UnitTests;

/// <summary>
/// Exercises the explicit local-only verification policy directly with caller-owned input and no provider dependencies.
/// </summary>
public sealed class LocalOnlyHostedCommitVerifierTests
{
    private static readonly Guid s_workspace = new("10000000-0000-0000-0000-000000000010");
    private static readonly Guid s_repository = new("20000000-0000-0000-0000-000000000077");
    private const string Commit = "a123456789012345678901234567890123456789";

    /// <summary>
    /// An admitted local commit can be recorded when the host deliberately omits provider verification.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task VerifyAsync_CommitIsValid_ReportsUnavailableHostedSource()
    {
        HostedCommitVerification result = await LocalOnlyHostedCommitVerifier.Instance.VerifyAsync(s_workspace, s_repository, Commit,
            TestContext.Current.CancellationToken);

        Assert.Equal(HostedCommitStatus.Unavailable, result.Status);
        Assert.Null(result.Source);
    }

    /// <summary>
    /// The local-only implementation still enforces the full commit contract.
    /// </summary>
    [Fact]
    public async Task VerifyAsync_CommitIsMalformed_RejectsCommit()
    {
        await Assert.ThrowsAsync<ArgumentException>("commit", async () =>
            await LocalOnlyHostedCommitVerifier.Instance.VerifyAsync(s_workspace, s_repository, "abbreviated",
                TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// A canceled request preserves the caller token in the propagated cancellation.
    /// </summary>
    [Fact]
    public async Task VerifyAsync_CallerIsCanceled_PropagatesCallerCancellation()
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await caller.CancelAsync();

        OperationCanceledException error = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await LocalOnlyHostedCommitVerifier.Instance.VerifyAsync(s_workspace, s_repository, Commit, caller.Token));

        Assert.Equal(caller.Token, error.CancellationToken);
    }
}
