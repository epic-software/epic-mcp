using Epic.Reviews;
using Epic.Testing;
using Epic.Workspace.Contracts;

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
    [Test]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task VerifyAsync_CommitIsValid_ReportsUnavailableHostedSource()
    {
        HostedCommitVerification result = await LocalOnlyHostedCommitVerifier.Instance.VerifyAsync(s_workspace, s_repository, Commit,
            TestContext.Current!.Execution.CancellationToken);

        await Assert.That(result.Status).IsEqualTo(HostedCommitStatus.Unavailable);
        await Assert.That(result.Source).IsNull();
    }

    /// <summary>
    /// The local-only implementation still enforces the full commit contract.
    /// </summary>
    [Test]
    public async Task VerifyAsync_CommitIsMalformed_RejectsCommit()
    {
        await Assert.That(async () =>
            await LocalOnlyHostedCommitVerifier.Instance.VerifyAsync(s_workspace, s_repository, "abbreviated",
                TestContext.Current!.Execution.CancellationToken)).ThrowsExactly<ArgumentOutOfRangeException>().WithParameterName("commit");
    }

    /// <summary>
    /// A canceled request preserves the caller token in the propagated cancellation.
    /// </summary>
    [Test]
    public async Task VerifyAsync_CallerIsCanceled_PropagatesCallerCancellation()
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current!.Execution.CancellationToken);
        await caller.CancelAsync();

        OperationCanceledException error = (await Assert.That(async () =>
            await LocalOnlyHostedCommitVerifier.Instance.VerifyAsync(s_workspace, s_repository, Commit, caller.Token)).Throws<OperationCanceledException>())!;

        await Assert.That(error.CancellationToken).IsEqualTo(caller.Token);
    }
}
