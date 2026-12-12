using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Findings;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Reviews.Tests.Acceptance;

/// <summary>
/// Pins Finding comment publication and replay through SQLite with substitute provider calls.
/// </summary>
public sealed class CommentPublicationAcceptanceTests
{
    private readonly CommentProviderProbe _probe = new();
    private Task<ReviewsScenario> Sut => CreateAsync(_probe);
    /// <summary>
    /// Both providers must receive the retained PR identity, exact text and captured placement, and replay must survive a restart.
    /// </summary>
    [Test]
    [Arguments("ado", false)]
    [Arguments("ado", true)]
    [Arguments("github", false)]
    [Arguments("github", true)]
    [EpicRequirement("BR-REVIEW-COMMENTS")]
    public async Task PostAsync_AdmittedFinding_PublishesOnceAndRetainsReceipt(string provider, bool inline)
    {
        // Arrange
        _probe.Provider = provider;
        await using ReviewsScenario scenario = await Sut;
        string id = await RegisterAsync(scenario, provider);
        var command = new PostFindingComment(ReviewsScenario.Workspace, id, "comment-revision", Guid.NewGuid(),
            "Exact **comment**\r\n\r\nSelected evidence.", inline ? new("src/file.cs", 3, 4, "head") : null);

        // Act
        FindingCommentReceipt posted = await PostAsync(scenario, command);

        // Assert
        await Assert.That(posted.Status).IsEqualTo(FindingCommentStatus.Posted);
        await Assert.That(posted.Body).IsEqualTo(command.Body);
        await Assert.That(posted.Placement).IsEqualTo(command.Placement);
        await Assert.That(posted.PostedAt).IsEqualTo(scenario.Clock.Now);
        (string Origin, PullRequestLocatorDto Identity, string Body, CommentAnchorDto? Placement) sent = await Assert.That(_probe.Posts).HasSingleItem();
        await Assert.That(sent.Origin).IsEqualTo("origin:" + provider);
        await Assert.That(sent.Identity.Repository.Provider).IsEqualTo(provider);
        await Assert.That(sent.Identity.Reference).IsEqualTo("number:42");
        await Assert.That(sent.Body).IsEqualTo(command.Body);
        await Assert.That(sent.Placement).IsEqualTo(command.Placement);
        await Assert.That(posted.Comment!.Kind).IsEqualTo(inline ? CommentKind.File : CommentKind.General);
        await scenario.RestartAsync();
        await Assert.That(await PostAsync(scenario, command)).IsEqualTo(posted);
        await Assert.That(_probe.Posts).HasSingleItem();
        Contracts.FindingDetail detail = (await scenario.FindingAsync(id))!;
        await Assert.That(detail.Comments.Single()).IsEqualTo(posted);
        await Assert.That(((await scenario.SnapshotAsync()).Findings.Items.Single()).HasPostedComment).IsTrue();
        Epic.Reviews.Contracts.Findings.FindingResponse original = await scenario.ExecuteAsync<IFindingService, Epic.Reviews.Contracts.Findings.FindingResponse>(
            (store, token) => store.GetAsync(id, token).AsTask());
        await Assert.That(original.Detail!.Notes).IsEmpty();
        await Assert.That(detail.CurrentRevision.Id).IsEqualTo("comment-revision");
    }

    /// <summary>
    /// Retains a provider receipt when Azure DevOps acknowledges the same pull request with a canonical locator.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-COMMENTS")]
    public async Task PostAsync_CanonicalProviderLocator_RetainsAcknowledgedReceipt()
    {
        var retained = new PullRequestLocatorDto(
            new("ado", "https://example.visualstudio.com", "{ABCDE123-1234-1234-1234-123456789ABC}"), "number:42");
        var canonical = new PullRequestLocatorDto(
            new("ado", "https://dev.azure.com/example", "abcde123-1234-1234-1234-123456789abc"), "number:42");
        var acknowledgement = new CommentReferenceDto(canonical, CommentKind.General, "7", "10");
        _probe.Provider = "ado";
        _probe.Acknowledgement = acknowledgement;
        _probe.ReceiptMatches = (origin, expected, actual) =>
            origin == "origin:ado" && expected == retained && actual == canonical;
        await using ReviewsScenario scenario = await Sut;
        string id = await RegisterAsync(scenario, "ado", repository: new(
            retained.Repository.Provider, retained.Repository.Organization, retained.Repository.NativeRepositoryId));
        var command = new PostFindingComment(ReviewsScenario.Workspace, id, "comment-revision",
            new Guid("10000000-0000-0000-0000-000000000022"), "Exact comment");

        FindingCommentReceipt posted = await PostAsync(scenario, command);

        await Assert.That(posted.Status).IsEqualTo(FindingCommentStatus.Posted);
        await Assert.That(posted.Comment).IsEqualTo(acknowledgement);
        (string Origin, PullRequestLocatorDto Identity, string Body, CommentAnchorDto? Placement) sent =
            await Assert.That(_probe.Posts).HasSingleItem();
        await Assert.That(sent).IsEqualTo(("origin:ado", retained, "Exact comment", (CommentAnchorDto?)null));
        Contracts.FindingDetail detail = (await scenario.FindingAsync(id))!;
        await Assert.That(detail.Comments.Single()).IsEqualTo(posted);
    }

    /// <summary>
    /// A changed payload cannot reuse a publication identity or obtain another provider write.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-COMMENTS")]
    public async Task PostAsync_ReusedKeyWithChangedBody_RejectsBeforeSecondDispatch()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        string id = await RegisterAsync(scenario, "github");
        var command = new PostFindingComment(ReviewsScenario.Workspace, id, "comment-revision", Guid.NewGuid(), "Original comment");
        await PostAsync(scenario, command);

        // Act
        Func<Task> act = () => PostAsync(scenario, command with { Body = "Other comment" });

        // Assert
        await Assert.That(act).ThrowsExactly<ReviewConflictException>();

        await Assert.That(_probe.Posts).HasSingleItem();
    }

    /// <summary>
    /// Foreign scope, stale revisions and uncaptured coordinates must never reach a provider.
    /// </summary>
    [Test]
    [Arguments("workspace")]
    [Arguments("revision")]
    [Arguments("path")]
    [Arguments("commit")]
    [Arguments("range")]
    [Arguments("missing-pr")]
    [EpicRequirement("BR-REVIEW-COMMENTS")]
    public async Task PostAsync_InvalidScopeOrPlacement_RejectsWithoutDispatch(string invalid)
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        string id = await RegisterAsync(scenario, "github", invalid != "missing-pr");
        var command = new PostFindingComment(invalid == "workspace" ? ReviewsScenario.ForeignWorkspace : ReviewsScenario.Workspace,
            id, invalid == "revision" ? "other-revision" : "comment-revision", Guid.NewGuid(), "Body",
            new(invalid == "path" ? "other.cs" : "src/file.cs", 3, invalid == "range" ? 99 : 4, invalid == "commit" ? "other-head" : "head"));

        // A Finding outside the workspace does not exist for the caller, a superseded revision conflicts with
        // what is retained, and a placement the evidence does not cover is invalid input.
        Type expected = invalid switch
        {
            "workspace" => typeof(ReviewNotFoundException),
            "revision" => typeof(ReviewConflictException),
            _ => typeof(ReviewValidationException)
        };

        // Act
        Func<Task> act = () => PostAsync(scenario, command);

        // Assert
        Exception error = (await Assert.That(act).Throws<Exception>())!;

        await Assert.That(error.GetType()).IsEqualTo(expected);
        await Assert.That(_probe.Posts).IsEmpty();
        await Assert.That((await scenario.FindingAsync(id))!.Comments).IsEmpty();
    }

    /// <summary>
    /// Losing a provider response must retain uncertainty and block redispatch even after restarting the host.
    /// </summary>
    [Test]
    [Arguments("ado")]
    [Arguments("github")]
    [EpicRequirement("BR-REVIEW-COMMENTS")]
    public async Task PostAsync_ProviderResponseLost_BlocksDuplicateAcrossRestart(string provider)
    {
        // Arrange
        _probe.Provider = provider;
        _probe.Failure = new PullRequestAccessException("Response lost.", PullRequestFailureKind.Unavailable) { WriteMayHaveCompleted = true };
        await using ReviewsScenario scenario = await Sut;
        string id = await RegisterAsync(scenario, provider);
        var command = new PostFindingComment(ReviewsScenario.Workspace, id, "comment-revision", Guid.NewGuid(), "Body");

        // Act
        FindingCommentReceipt uncertain = await PostAsync(scenario, command);

        // Assert
        await Assert.That(uncertain.Status).IsEqualTo(FindingCommentStatus.Uncertain);
        await Assert.That(uncertain.Comment).IsNull();
        await Assert.That(((await scenario.SnapshotAsync()).Findings.Items.Single()).HasPostedComment).IsFalse();
        await scenario.RestartAsync();
        _probe.Failure = null;
        await Assert.That(await PostAsync(scenario, command)).IsEqualTo(uncertain);
        await Assert.That(_probe.Posts).HasSingleItem();
        await Assert.That((await scenario.FindingAsync(id))!.Comments.Single()).IsEqualTo(uncertain);
    }

    /// <summary>
    /// A known permission rejection may retry the same exact operation after credentials or permissions are corrected.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-COMMENTS")]
    public async Task PostAsync_KnownPermissionRejection_AllowsExplicitSameKeyRetry()
    {
        // Arrange
        _probe.Provider = "ado";
        _probe.Failure = new PullRequestAccessException("Permission denied.", PullRequestFailureKind.Permission);
        await using ReviewsScenario scenario = await Sut;
        string id = await RegisterAsync(scenario, "ado");
        var command = new PostFindingComment(ReviewsScenario.Workspace, id, "comment-revision", Guid.NewGuid(), "Body");

        // Act
        FindingCommentStatus actual = (await PostAsync(scenario, command)).Status;

        // Assert
        await Assert.That(actual).IsEqualTo(FindingCommentStatus.Rejected);
        _probe.Failure = null;

        FindingCommentReceipt posted = await PostAsync(scenario, command);

        await Assert.That(posted.Status).IsEqualTo(FindingCommentStatus.Posted);
        await Assert.That(_probe.Posts.Count).IsEqualTo(2);
        await Assert.That((await scenario.FindingAsync(id))!.Comments.Single()).IsEqualTo(posted);
    }

    /// <summary>
    /// A provider failure that leaves no doubt about the write may retry the same exact operation, whatever its kind.
    /// </summary>
    [Test]
    [Arguments(PullRequestFailureKind.Unavailable)]
    [Arguments(PullRequestFailureKind.InvalidResponse)]
    [Arguments(PullRequestFailureKind.IncompleteDetail)]
    [EpicRequirement("BR-REVIEW-COMMENTS")]
    public async Task PostAsync_FailureWithoutDoubtAboutTheWrite_AllowsExplicitSameKeyRetry(PullRequestFailureKind kind)
    {
        // Arrange
        _probe.Provider = "github";
        _probe.Failure = new PullRequestAccessException("Pull request not found.", kind);
        await using ReviewsScenario scenario = await Sut;
        string id = await RegisterAsync(scenario, "github");
        var command = new PostFindingComment(ReviewsScenario.Workspace, id, "comment-revision", Guid.NewGuid(), "Body");

        // Act
        FindingCommentReceipt rejected = await PostAsync(scenario, command);

        // Assert
        await Assert.That(rejected.Status).IsEqualTo(FindingCommentStatus.Rejected);
        await Assert.That(rejected.Message).IsEqualTo("Pull request not found.");
        _probe.Failure = null;

        FindingCommentReceipt posted = await PostAsync(scenario, command);

        await Assert.That(posted.Status).IsEqualTo(FindingCommentStatus.Posted);
        await Assert.That(_probe.Posts.Count).IsEqualTo(2);
        await Assert.That((await scenario.FindingAsync(id))!.Comments.Single()).IsEqualTo(posted);
    }

    /// <summary>
    /// A failure that leaves the write in doubt must block redispatch, also when its kind names a refusal.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-COMMENTS")]
    public async Task PostAsync_FailureThatLeavesTheWriteInDoubt_BlocksRedispatchWhateverItsKind()
    {
        // Arrange
        _probe.Failure = new PullRequestAccessException("Rate limited.", PullRequestFailureKind.RateLimit) { WriteMayHaveCompleted = true };
        await using ReviewsScenario scenario = await Sut;
        string id = await RegisterAsync(scenario, "github");
        var command = new PostFindingComment(ReviewsScenario.Workspace, id, "comment-revision", Guid.NewGuid(), "Body");

        // Act
        FindingCommentReceipt uncertain = await PostAsync(scenario, command);

        // Assert
        await Assert.That(uncertain.Status).IsEqualTo(FindingCommentStatus.Uncertain);
        _probe.Failure = null;
        await Assert.That(await PostAsync(scenario, command)).IsEqualTo(uncertain);
        await Assert.That(_probe.Posts).HasSingleItem();
    }

    /// <summary>
    /// Simultaneous publishers must obtain one durable dispatch claim rather than two provider comments.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-COMMENTS")]
    public async Task PostAsync_ConcurrentIdenticalIntent_DispatchesOnce()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        string id = await RegisterAsync(scenario, "github");
        var command = new PostFindingComment(ReviewsScenario.Workspace, id, "comment-revision", Guid.NewGuid(), "Body");

        // Act
        FindingCommentReceipt[] receipts = await Task.WhenAll(PostAsync(scenario, command), PostAsync(scenario, command));

        // Assert
        await Assert.That(_probe.Posts).HasSingleItem();
        await Assert.That(receipts).Contains(receipt => receipt.Status == FindingCommentStatus.Posted);
        await Assert.That((await PostAsync(scenario, command)).Status).IsEqualTo(FindingCommentStatus.Posted);
    }

    /// <summary>
    /// Caller cancellation after provider acknowledgement cannot erase the durable publication receipt.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-COMMENTS")]
    public async Task PostAsync_CancelledAfterProviderAcknowledgement_RetainsSuccess()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        string id = await RegisterAsync(scenario, "github");
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(scenario.Token);
        _probe.AfterDispatch = caller.Cancel;
        var command = new PostFindingComment(ReviewsScenario.Workspace, id, "comment-revision", Guid.NewGuid(), "Body");

        // Act
        FindingCommentReceipt posted = await scenario.ExecuteAsync<IFindingCommentService, FindingCommentReceipt>((service, _) => service.PostAsync(command, caller.Token));

        // Assert
        await Assert.That(caller.IsCancellationRequested).IsTrue();
        await Assert.That(posted.Status).IsEqualTo(FindingCommentStatus.Posted);
        await Assert.That((await scenario.FindingAsync(id))!.Comments.Single()).IsEqualTo(posted);
        await Assert.That(_probe.Posts).HasSingleItem();
    }

    /// <summary>
    /// A failed receipt update after provider acceptance leaves the durable claim unresolved.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-COMMENTS")]
    public async Task PostAsync_ReceiptSaveFailsAfterProviderAcceptance_PreservesUncertainty()
    {
        await using ReviewsScenario scenario = await Sut;
        string id = await RegisterAsync(scenario, "github");
        var command = new PostFindingComment(ReviewsScenario.Workspace, id, "comment-revision", Guid.NewGuid(), "Original comment");
        await using (Epic.Reviews.Data.Sql.ReviewsDbContext db = scenario.OpenContext())
        {
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TRIGGER fail_comment_receipt BEFORE UPDATE ON FindingCommentPublications
                BEGIN SELECT RAISE(ABORT, 'receipt write refused'); END;
                """, scenario.Token);
        }

        ReviewStorageException failure = (await Assert.That(() => PostAsync(scenario, command)).ThrowsExactly<ReviewStorageException>())!;
        await Assert.That(failure.Failure).IsEqualTo(ReviewStorageFailure.OutcomeUnknown);
        await Assert.That(_probe.Posts).HasSingleItem();

        await scenario.RestartAsync();
        Contracts.FindingDetail detail = (await scenario.FindingAsync(id))!;
        await Assert.That(detail.Comments.Single().Status).IsEqualTo(FindingCommentStatus.Uncertain);
        await Assert.That((await PostAsync(scenario, command)).Status).IsEqualTo(FindingCommentStatus.Uncertain);
        await Assert.That(_probe.Posts).HasSingleItem();
    }

    /// <summary>
    /// An explicit assignment reader governs the full workflow even when the host catalog assigns no repositories.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-SCOPE")]
    [EpicRequirement("BR-REVIEW-COMMENTS")]
    public async Task ExplicitAssignments_RaiseListDecideAndPublish_UseTheSameScope()
    {
        var assignments = new ScenarioCatalog();
        _probe.Provider = "github";
        var activity = new PublicationScopeProbe();
        await using ReviewsScenario scenario = await CreateAsync(_probe, assignments, ReviewsScenario.ForeignWorkspace, activity);
        scenario.Catalog.Access = WorkspaceAccess.Only(ReviewsScenario.Workspace);
        scenario.Catalog.AssignRepository = false;

        RegisteredFlag raised = await scenario.RaiseAsync("assigned");
        RegisteredFlag revised = await RetryEvidence.ReviseAsync(scenario, RetryEvidence.Revision() with { FlagId = raised.Id });
        await Assert.That(revised.Id).IsEqualTo(raised.Id);
        ReviewSnapshot overview = await scenario.SnapshotAsync();
        FlagSummary listed = await Assert.That(overview.Flags.Items).HasSingleItem();
        await Assert.That(listed.Id).IsEqualTo(raised.Id);
        FlagDecisionReceipt decision = await scenario.DecideAsync(raised.Id, FlagVerdict.Accepted, expectedRevisionId: revised.RevisionId);
        await Assert.That(decision.FindingId).IsNotNull();

        string findingId = await RegisterAsync(scenario, "github");
        var command = new PostFindingComment(ReviewsScenario.Workspace, findingId, "comment-revision", Guid.NewGuid(), "Body");
        Guid? ownerAtDispatch = null;
        _probe.AfterDispatch = () => ownerAtDispatch = activity.HeldWorkspace;
        FindingCommentReceipt posted = await PostAsync(scenario, command);
        await Assert.That(posted.Status).IsEqualTo(FindingCommentStatus.Posted);
        await Assert.That(_probe.Posts).HasSingleItem();
        await Assert.That(ownerAtDispatch).IsEqualTo(ReviewsScenario.ForeignWorkspace);
        await Assert.That(activity.HeldWorkspace).IsNull();
        await Assert.That(scenario.Catalog.MembershipReads).IsEmpty();

        scenario.Catalog.Access = WorkspaceAccess.Only(ReviewsScenario.ForeignWorkspace);
        ReviewSnapshot limited = await scenario.SnapshotAsync();
        await Assert.That(limited.Flags.Items).IsEmpty();
        await Assert.That(limited.Findings.Items).IsEmpty();
        await Assert.That(await scenario.FlagAsync(raised.Id)).IsNull();
    }

    /// <summary>
    /// Acknowledges an exact comment receipt after its noninitial evidence revision has been superseded.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-COMMENTS")]
    public async Task PostAsync_ExactReceiptForSupersededRevision_ReplaysWithoutDispatch()
    {
        _probe.Provider = "github";
        await using ReviewsScenario scenario = await Sut;
        string id = await RegisterAsync(scenario, "github");
        async Task AdvanceAsync(string revisionId)
        {
            ConcernContentRevision revision = FindingRequestMapper.Admit(new RegisterFindingRequest("not-retained", "Updated", "Evidence", "owner",
                "REPO", revisionId, 1, "High", "", ReviewsScenario.Repository, new EvidencePayload())).Revision;
            await scenario.ExecuteAsync<IFindingRevisionStorageService, bool>((store, token) =>
                store.ReviseAsync(new(id), revision, scenario.Clock.Now.AddMinutes(1), token));
        }

        await AdvanceAsync("middle");
        var command = new PostFindingComment(ReviewsScenario.Workspace, id, "middle", Guid.NewGuid(), "Original text");
        FindingCommentReceipt posted = await PostAsync(scenario, command);
        await AdvanceAsync("latest");
        await scenario.RestartAsync();

        await Assert.That(posted.Status).IsEqualTo(FindingCommentStatus.Posted);
        await Assert.That(await PostAsync(scenario, command)).IsEqualTo(posted);
        await Assert.That(() => PostAsync(scenario, command with { Body = "Different text" })).ThrowsExactly<ReviewConflictException>();
        await Assert.That(() => PostAsync(scenario, command with { OperationKey = Guid.NewGuid() })).ThrowsExactly<ReviewConflictException>();
        await Assert.That(_probe.Posts).HasSingleItem();
    }

    private static Task<FindingCommentReceipt> PostAsync(ReviewsScenario scenario, PostFindingComment command) =>
        scenario.ExecuteAsync<IFindingCommentService, FindingCommentReceipt>((service, token) => service.PostAsync(command, token));

    private static Task<ReviewsScenario> CreateAsync(CommentProviderProbe probe, IWorkspaceRepositoryAssignments? assignments = null,
        Guid? durableOwner = null, IWorkspaceActivity? activity = null) => ReviewsScenario.CreateAsync((services, _) =>
    {
        services.AddSingleton<IPullRequestCommentService>(probe);
        services.AddSingleton<IGitOriginQueryService>(probe);
        if (activity is not null)
        {
            services.AddSingleton(activity);
        }
    }, assignments: assignments, durableOwner: durableOwner);

    private sealed class PublicationScopeProbe : IWorkspaceActivity
    {
        internal Guid? HeldWorkspace { get; private set; }

        public IDisposable Acquire(Guid workspaceId, bool exclusive = false)
        {
            HeldWorkspace = workspaceId;
            return new Lease(this);
        }

        private sealed class Lease(PublicationScopeProbe probe) : IDisposable
        {
            public void Dispose() => probe.HeldWorkspace = null;
        }
    }

    private static async Task<string> RegisterAsync(ReviewsScenario scenario, string provider, bool withPull = true,
        PullRequestRepositoryPayload? repository = null)
    {
        PullRequestPayload? pull = withPull ? new(repository ?? new(provider, "organization", "repository"), 42, null, null,
            "topic", "main", "Change", "active", false, "Author", null, null, null, scenario.Clock.Now) : null;
        var request = new RegisterFindingRequest("comment-finding", "Concern", "Consequence", "owner", "REPO", "comment-revision", 1,
            "High", "", ReviewsScenario.Repository, new(CodeExcerpts: [new(new("REPO", "head", "src/file.cs", "2-5"),
                "two\r\nthree\r\nfour\r\nfive", "primary")]), PullRequest: pull);
        Epic.Reviews.Contracts.Findings.FindingResponse finding = await scenario.ExecuteAsync<IFindingService, Epic.Reviews.Contracts.Findings.FindingResponse>((service, token) => service.RegisterAsync(request, token).AsTask());
        return finding.Id;
    }

    private sealed class CommentProviderProbe : IPullRequestCommentService, IGitOriginQueryService
    {
        internal List<(string Origin, PullRequestLocatorDto Identity, string Body, CommentAnchorDto? Placement)> Posts { get; } = [];
        internal Exception? Failure { get; set; }
        internal string Provider { get; set; } = "github";
        internal Action? AfterDispatch { get; set; }

        /// <summary>
        /// Supplies a provider receipt with a locator independent of the posted request.
        /// </summary>
        internal CommentReferenceDto? Acknowledgement { get; set; }

        /// <summary>
        /// Defines which issued and acknowledged locators the provider recognizes as equivalent.
        /// </summary>
        internal Func<string, PullRequestLocatorDto, PullRequestLocatorDto, bool>? ReceiptMatches { get; set; }

        /// <summary>
        /// Applies the configured provider comparison to the exact origin and locator pair.
        /// </summary>
        public bool MatchesReceipt(string origin, PullRequestLocatorDto expected, PullRequestLocatorDto actual) =>
            ReceiptMatches?.Invoke(origin, expected, actual) ?? expected == actual;

        public Task<string> GetOriginAsync(string? checkoutPath, CancellationToken cancellationToken) =>
            Task.FromResult("origin:" + Provider);
        /// <summary>
        /// Records the dispatched request and returns the configured provider response.
        /// </summary>
        public Task<CommentReferenceDto> PostAsync(string origin, PullRequestLocatorDto identity, string content, CommentAnchorDto? anchor, CancellationToken cancellationToken)
        {
            Posts.Add((origin, identity, content, anchor));
            AfterDispatch?.Invoke();
            return Failure is { } failure ? Task.FromException<CommentReferenceDto>(failure)
                : Task.FromResult(Acknowledgement ?? new CommentReferenceDto(identity, anchor is null ? CommentKind.General : CommentKind.File, "comment-7", "thread-10"));
        }
        public Task<CommentReferenceDto> ReplyAsync(string origin, CommentReferenceDto target, string content, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task EditAsync(string origin, CommentReferenceDto target, string content, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task DeleteAsync(string origin, CommentReferenceDto target, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
