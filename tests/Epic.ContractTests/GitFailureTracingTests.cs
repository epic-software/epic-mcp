using System.Collections.Concurrent;
using System.Diagnostics;
using Epic.Infra.Git;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.ContractTests;

/// <summary>
/// Uses Git's real exit codes and messages to verify which local failures the host can report.
/// </summary>
[Property("Requirement", "failure-tracing-git")]
public sealed class GitFailureTracingTests
{
    [Test]
    public async Task RunAsync_UnexpectedRevisionAndMissingOrigin_AreReportedButAnAcceptedProbeIsQuiet(CancellationToken cancellationToken)
    {
        using var fixture = new GitCheckoutFixture();
        await fixture.GitAsync(["init", "--template=", "-b", "main"], cancellationToken);
        var recorded = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Epic.Infra.Git",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = recorded.Enqueue
        };
        ActivitySource.AddActivityListener(listener);
        using Activity trace = new Activity("Git command test").SetIdFormat(ActivityIdFormat.W3C).Start();
        GitCheckout checkout = await GitDiffCommand.OpenAsync(fixture.Path, cancellationToken);

        GitDiffResult missing = await GitDiffCommand.RunAsync(checkout, ["rev-parse", "--verify", "missing"], 4096, null, cancellationToken);
        GitDiffResult accepted = await GitDiffCommand.RunAsync(checkout, ["rev-parse", "--verify", "--quiet", "refs/heads/master"],
            4096, new HashSet<int> { 0, 1 }, cancellationToken);
        PullRequestAccessException? origin = await Assert.That(() => new GitOriginQueryService().GetOriginAsync(fixture.Path, cancellationToken))
            .ThrowsExactly<PullRequestAccessException>();

        await Assert.That(missing.Reason).IsEqualTo(GitFailureReason.UnknownRevision);
        await Assert.That(accepted.ExitCode).IsEqualTo(1);
        await Assert.That(accepted.Reason).IsEqualTo(GitFailureReason.None);
        await Assert.That(origin!.Message).Contains("needs a Git origin remote");
        Activity[] failures = recorded.Where(activity => activity.TraceId == trace.TraceId && activity.Status == ActivityStatusCode.Error).ToArray();
        await Assert.That(failures.Select(activity => activity.GetTagItem("epic.git.reason") as string ?? "")).IsEquivalentTo(
            new[] { "UnknownRevision", "NoOrigin" }, CollectionOrdering.Matching);
        await Assert.That(failures.Select(activity => activity.GetTagItem("epic.git.stderr")).All(value => value is null)).IsTrue();
        await Assert.That(failures.All(activity => activity.GetCustomProperty("epic.git.stderr") is string)).IsTrue();
    }

    [Test]
    [Arguments("fatal: detected dubious ownership in repository at '/checkout'", "DubiousOwnership")]
    [Arguments("fatal: not a git repository", "NotRepository")]
    [Arguments("fatal: bad revision 'typo'", "UnknownRevision")]
    [Arguments("fatal: Unable to create '/checkout/.git/index.lock': File exists", "LockFile")]
    [Arguments("error: No such remote 'origin'", "NoOrigin")]
    [Arguments("fatal: unfamiliar text", "Other")]
    public async Task Classify_KnownGitMessages_MapToStableReasons(string message, string reason) =>
        await Assert.That(GitDiagnostics.Classify(message).ToString()).IsEqualTo(reason);

    [Test]
    public async Task MaskStandardError_MasksCredentialsAndBoundsTheCapture()
    {
        string masked = GitDiagnostics.MaskStandardError("fatal:\r\n https://user:token@host/repo\0");
        string partial = GitDiagnostics.MaskStandardError(" https://user:" + new string('x', 2048));
        await Assert.That(masked).IsEqualTo("fatal: https://***@host/repo");
        await Assert.That(partial).IsEqualTo(" https://***");
    }
}
