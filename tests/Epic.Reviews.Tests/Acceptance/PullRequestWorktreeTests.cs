using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Testing;
using Epic.Workspace.Contracts;

namespace Epic.Reviews.Tests.Acceptance;

/// <summary>
/// Pins Reviews handoff of the provider head to Workspace and refusal before provider access for an unassigned repository.
/// </summary>
public sealed class PullRequestWorktreeTests
{
    private static readonly Guid s_workspace = new("0e1fc17d-f9cb-4aa9-b41e-b5139c9b656d");
    private static readonly Guid s_repository = new("fce2ffa0-0629-45cb-9f7d-50d44df360b7");
    private static readonly PullRequestLocatorDto s_identity = new(new("github", "https://github.com/team", "17"), "number:42");

    /// <summary>
    /// Sends the observed ref, commit and checkout origin unchanged and returns the opaque worktree identifier.
    /// </summary>
    [Test, EpicRequirement("BR-REVIEW-WORKTREE")]
    public async Task OpenAsync_AssignedRepository_PassesVerifiedHeadToWorkspace(CancellationToken cancellationToken)
    {
        var ports = new Ports();
        var worktrees = new PullRequestWorktrees(ports, ports, ports, ports);

        WorkspaceReviewWorktree opened = await worktrees.OpenAsync(s_workspace, s_repository, s_identity, cancellationToken);

        await Assert.That(opened.Id).IsEqualTo("opaque-worktree");
        await Assert.That(ports.ReadOrigin).IsTrue();
        await Assert.That(ports.ReadIdentity).IsEqualTo(s_identity);
        await Assert.That(ports.OpenedHead).IsEqualTo(ports.VerifiedHead);
    }

    /// <summary>
    /// Rejects a repository outside the workspace before reading an origin, querying a provider or writing a worktree.
    /// </summary>
    [Test, EpicRequirement("BR-REVIEW-WORKTREE")]
    [Arguments(false)]
    [Arguments(true)]
    public async Task OpenAsync_UnassignedOrExternalRepository_StopsBeforeOriginAndProvider(bool external, CancellationToken cancellationToken)
    {
        var ports = new Ports(external);
        var worktrees = new PullRequestWorktrees(ports, ports, ports, ports);

        PullRequestAccessException? failure = await Assert.That(() =>
            worktrees.OpenAsync(external ? s_workspace : Guid.NewGuid(), s_repository, s_identity, cancellationToken)).ThrowsExactly<PullRequestAccessException>();

        await Assert.That(failure!.Kind).IsEqualTo(PullRequestFailureKind.Validation);
        await Assert.That(ports.ReadOrigin).IsFalse();
        await Assert.That(ports.ReadIdentity).IsNull();
        await Assert.That(ports.OpenedHead).IsNull();
    }

    private sealed class Ports(bool external = false) : IWorkspaceWorktreeEligibility, IGitOriginQueryService, IPullRequestHeadReader, IWorkspaceWorktrees
    {
        private const string Origin = "https://github.com/team/repository.git";
        private static readonly string s_checkout = Path.Combine(Path.GetTempPath(), "workspace", "repository");

        /// <summary>
        /// Records whether Reviews resolved a checkout origin.
        /// </summary>
        internal bool ReadOrigin { get; private set; }

        /// <summary>
        /// Records the identity passed to the provider.
        /// </summary>
        internal PullRequestLocatorDto? ReadIdentity { get; private set; }

        /// <summary>
        /// Records the verified target passed to Workspace.
        /// </summary>
        internal WorkspaceReviewHead? OpenedHead { get; private set; }

        /// <summary>
        /// Supplies a provider head with a full commit and one exact fetch ref.
        /// </summary>
        internal WorkspaceReviewHead VerifiedHead { get; } = new(42, Origin, new(Origin), "refs/pull/42/head",
            GitObjectId.TryParse(new string('a', 40), out GitObjectId? commit) ? commit : throw new InvalidOperationException());

        /// <summary>
        /// Exposes the checkout only within its assigned workspace and organization.
        /// </summary>
        public ReviewWorktreeCheckout Resolve(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken) =>
            workspaceId == s_workspace && repositoryId == s_repository
                ? external ? new(ReviewWorktreeEligibility.RequiresManagedCheckout, null) : new(ReviewWorktreeEligibility.Ready, s_checkout)
                : new(ReviewWorktreeEligibility.Unavailable, null);

        /// <summary>
        /// Records an origin read for the registered checkout.
        /// </summary>
        public async Task<string> GetOriginAsync(string? repositoryPath, CancellationToken cancellationToken)
        {
            await Assert.That(repositoryPath).IsEqualTo(s_checkout);
            ReadOrigin = true;
            return Origin;
        }

        /// <summary>
        /// Verifies the origin used to request the provider head.
        /// </summary>
        public async Task<WorkspaceReviewHead> ReadHeadAsync(string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken)
        {
            await Assert.That(origin).IsEqualTo(Origin);
            ReadIdentity = identity;
            return VerifiedHead;
        }

        /// <summary>
        /// Records the exact provider head supplied to the assigned workspace repository.
        /// </summary>
        public async Task<WorkspaceReviewWorktree> OpenReviewAsync(Guid workspaceId, Guid repositoryId, WorkspaceReviewHead head,
            CancellationToken cancellationToken)
        {
            await Assert.That(workspaceId).IsEqualTo(s_workspace);
            await Assert.That(repositoryId).IsEqualTo(s_repository);
            OpenedHead = head;
            return new("opaque-worktree");
        }
    }
}
