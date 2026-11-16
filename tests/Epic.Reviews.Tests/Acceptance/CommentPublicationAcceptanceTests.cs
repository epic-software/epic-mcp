using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Findings;
using Epic.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Epic.Reviews.Tests.Acceptance;

public sealed class CommentPublicationAcceptanceTests
{
    /// <summary>
    /// Both providers must receive the retained PR identity, exact text and captured placement, and replay must survive a restart.
    /// </summary>
    [Theory]
    [InlineData("ado", false)]
    [InlineData("ado", true)]
    [InlineData("github", false)]
    [InlineData("github", true)]
    [EpicRequirement("BR-REVIEW-COMMENTS")]
    public async Task PostAsync_AdmittedFinding_PublishesOnceAndRetainsReceipt(string provider, bool inline)
    {
        var probe = new CommentProviderProbe { Provider = provider };
        await using ReviewsScenario scenario = await CreateAsync(probe);
        string id = await RegisterAsync(scenario, provider);
        var command = new PostFindingComment(ReviewsScenario.Workspace, id, "comment-revision", Guid.NewGuid(),
            "Exact **comment**\r\n\r\nSelected evidence.", inline ? new("src/file.cs", 3, 4, "head") : null);

        FindingCommentReceipt posted = await PostAsync(scenario, command);

        Assert.Equal(FindingCommentStatus.Posted, posted.Status);
        Assert.Equal(command.Body, posted.Body);
        Assert.Equal(command.Placement, posted.Placement);
        Assert.Equal(scenario.Clock.Now, posted.PostedAt);
        (string Origin, PullRequestLocatorDto Identity, string Body, CommentAnchorDto? Placement) sent = Assert.Single(probe.Posts);
        Assert.Equal("origin:" + provider, sent.Origin);
        Assert.Equal(provider, sent.Identity.Repository.Provider);
        Assert.Equal("number:42", sent.Identity.Reference);
        Assert.Equal(command.Body, sent.Body);
        Assert.Equal(command.Placement, sent.Placement);
        Assert.Equal(inline ? CommentKind.File : CommentKind.General, posted.Comment!.Kind);
        await scenario.RestartAsync();
        Assert.Equal(posted, await PostAsync(scenario, command));
        Assert.Single(probe.Posts);
        Contracts.FindingDetail detail = (await scenario.FindingAsync(id))!;
        Assert.Equal(posted, Assert.Single(detail.Comments));
        Assert.True(Assert.Single((await scenario.SnapshotAsync()).Findings.Items).HasPostedComment);
        Epic.Reviews.Contracts.Findings.FindingResponse original = (await scenario.ExecuteAsync<IFindingService, Epic.Reviews.Contracts.Findings.FindingResponse?>((store, token) => store.GetAsync(id, token).AsTask()))!;
        Assert.Empty(original.Detail!.Notes);
        Assert.Equal("comment-revision", detail.CurrentRevision.Id);
    }

    /// <summary>
    /// A changed payload cannot reuse a publication identity or obtain another provider write.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-COMMENTS")]
    public async Task PostAsync_ReusedKeyWithChangedBody_RejectsBeforeSecondDispatch()
    {
        var probe = new CommentProviderProbe();
        await using ReviewsScenario scenario = await CreateAsync(probe);
        string id = await RegisterAsync(scenario, "github");
        var command = new PostFindingComment(ReviewsScenario.Workspace, id, "comment-revision", Guid.NewGuid(), "Original comment");
        await PostAsync(scenario, command);

        await Assert.ThrowsAsync<ReviewConflictException>(() => PostAsync(scenario, command with { Body = "Other comment" }));

        Assert.Single(probe.Posts);
    }

    /// <summary>
    /// Foreign scope, stale revisions and uncaptured coordinates must never reach a provider.
    /// </summary>
    [Theory]
    [InlineData("workspace")]
    [InlineData("revision")]
    [InlineData("path")]
    [InlineData("commit")]
    [InlineData("range")]
    [InlineData("missing-pr")]
    [EpicRequirement("BR-REVIEW-COMMENTS")]
    public async Task PostAsync_InvalidScopeOrPlacement_RejectsWithoutDispatch(string invalid)
    {
        var probe = new CommentProviderProbe();
        await using ReviewsScenario scenario = await CreateAsync(probe);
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
        Exception error = await Assert.ThrowsAnyAsync<Exception>(() => PostAsync(scenario, command));

        Assert.IsType(expected, error);
        Assert.Empty(probe.Posts);
        Assert.Empty((await scenario.FindingAsync(id))!.Comments);
    }

    /// <summary>
    /// Losing a provider response must retain uncertainty and block redispatch even after restarting the host.
    /// </summary>
    [Theory]
    [InlineData("ado")]
    [InlineData("github")]
    [EpicRequirement("BR-REVIEW-COMMENTS")]
    public async Task PostAsync_ProviderResponseLost_BlocksDuplicateAcrossRestart(string provider)
    {
        var probe = new CommentProviderProbe
        {
            Provider = provider,
            Failure = new PullRequestAccessException("Response lost.", PullRequestFailureKind.Unavailable) { WriteMayHaveCompleted = true }
        };
        await using ReviewsScenario scenario = await CreateAsync(probe);
        string id = await RegisterAsync(scenario, provider);
        var command = new PostFindingComment(ReviewsScenario.Workspace, id, "comment-revision", Guid.NewGuid(), "Body");

        FindingCommentReceipt uncertain = await PostAsync(scenario, command);

        Assert.Equal(FindingCommentStatus.Uncertain, uncertain.Status);
        Assert.Null(uncertain.Comment);
        Assert.False(Assert.Single((await scenario.SnapshotAsync()).Findings.Items).HasPostedComment);
        await scenario.RestartAsync();
        probe.Failure = null;
        Assert.Equal(uncertain, await PostAsync(scenario, command));
        Assert.Single(probe.Posts);
        Assert.Equal(uncertain, Assert.Single((await scenario.FindingAsync(id))!.Comments));
    }

    /// <summary>
    /// A known permission rejection may retry the same exact operation after credentials or permissions are corrected.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-COMMENTS")]
    public async Task PostAsync_KnownPermissionRejection_AllowsExplicitSameKeyRetry()
    {
        var probe = new CommentProviderProbe { Provider = "ado", Failure = new PullRequestAccessException("Permission denied.", PullRequestFailureKind.Permission) };
        await using ReviewsScenario scenario = await CreateAsync(probe);
        string id = await RegisterAsync(scenario, "ado");
        var command = new PostFindingComment(ReviewsScenario.Workspace, id, "comment-revision", Guid.NewGuid(), "Body");
        Assert.Equal(FindingCommentStatus.Rejected, (await PostAsync(scenario, command)).Status);
        probe.Failure = null;

        FindingCommentReceipt posted = await PostAsync(scenario, command);

        Assert.Equal(FindingCommentStatus.Posted, posted.Status);
        Assert.Equal(2, probe.Posts.Count);
        Assert.Equal(posted, Assert.Single((await scenario.FindingAsync(id))!.Comments));
    }

    /// <summary>
    /// A provider failure that leaves no doubt about the write may retry the same exact operation, whatever its kind.
    /// </summary>
    [Theory]
    [InlineData(PullRequestFailureKind.Unavailable)]
    [InlineData(PullRequestFailureKind.InvalidResponse)]
    [InlineData(PullRequestFailureKind.IncompleteDetail)]
    [EpicRequirement("BR-REVIEW-COMMENTS")]
    public async Task PostAsync_FailureWithoutDoubtAboutTheWrite_AllowsExplicitSameKeyRetry(PullRequestFailureKind kind)
    {
        var probe = new CommentProviderProbe { Provider = "github", Failure = new PullRequestAccessException("Pull request not found.", kind) };
        await using ReviewsScenario scenario = await CreateAsync(probe);
        string id = await RegisterAsync(scenario, "github");
        var command = new PostFindingComment(ReviewsScenario.Workspace, id, "comment-revision", Guid.NewGuid(), "Body");
        FindingCommentReceipt rejected = await PostAsync(scenario, command);
        Assert.Equal(FindingCommentStatus.Rejected, rejected.Status);
        Assert.Equal("Pull request not found.", rejected.Message);
        probe.Failure = null;

        FindingCommentReceipt posted = await PostAsync(scenario, command);

        Assert.Equal(FindingCommentStatus.Posted, posted.Status);
        Assert.Equal(2, probe.Posts.Count);
        Assert.Equal(posted, Assert.Single((await scenario.FindingAsync(id))!.Comments));
    }

    /// <summary>
    /// A failure that leaves the write in doubt must block redispatch, also when its kind names a refusal.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-COMMENTS")]
    public async Task PostAsync_FailureThatLeavesTheWriteInDoubt_BlocksRedispatchWhateverItsKind()
    {
        var probe = new CommentProviderProbe
        {
            Failure = new PullRequestAccessException("Rate limited.", PullRequestFailureKind.RateLimit) { WriteMayHaveCompleted = true }
        };
        await using ReviewsScenario scenario = await CreateAsync(probe);
        string id = await RegisterAsync(scenario, "github");
        var command = new PostFindingComment(ReviewsScenario.Workspace, id, "comment-revision", Guid.NewGuid(), "Body");

        FindingCommentReceipt uncertain = await PostAsync(scenario, command);

        Assert.Equal(FindingCommentStatus.Uncertain, uncertain.Status);
        probe.Failure = null;
        Assert.Equal(uncertain, await PostAsync(scenario, command));
        Assert.Single(probe.Posts);
    }

    /// <summary>
    /// Simultaneous publishers must obtain one durable dispatch claim rather than two provider comments.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-COMMENTS")]
    public async Task PostAsync_ConcurrentIdenticalIntent_DispatchesOnce()
    {
        var probe = new CommentProviderProbe();
        await using ReviewsScenario scenario = await CreateAsync(probe);
        string id = await RegisterAsync(scenario, "github");
        var command = new PostFindingComment(ReviewsScenario.Workspace, id, "comment-revision", Guid.NewGuid(), "Body");

        FindingCommentReceipt[] receipts = await Task.WhenAll(PostAsync(scenario, command), PostAsync(scenario, command));

        Assert.Single(probe.Posts);
        Assert.Contains(receipts, receipt => receipt.Status == FindingCommentStatus.Posted);
        Assert.Equal(FindingCommentStatus.Posted, (await PostAsync(scenario, command)).Status);
    }

    /// <summary>
    /// Caller cancellation after provider acknowledgement cannot erase the durable publication receipt.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-COMMENTS")]
    public async Task PostAsync_CancelledAfterProviderAcknowledgement_RetainsSuccess()
    {
        var probe = new CommentProviderProbe();
        await using ReviewsScenario scenario = await CreateAsync(probe);
        string id = await RegisterAsync(scenario, "github");
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(scenario.Token);
        probe.AfterDispatch = caller.Cancel;
        var command = new PostFindingComment(ReviewsScenario.Workspace, id, "comment-revision", Guid.NewGuid(), "Body");

        FindingCommentReceipt posted = await scenario.ExecuteAsync<IFindingCommentService, FindingCommentReceipt>((service, _) => service.PostAsync(command, caller.Token));

        Assert.True(caller.IsCancellationRequested);
        Assert.Equal(FindingCommentStatus.Posted, posted.Status);
        Assert.Equal(posted, Assert.Single((await scenario.FindingAsync(id))!.Comments));
        Assert.Single(probe.Posts);
    }

    private static Task<FindingCommentReceipt> PostAsync(ReviewsScenario scenario, PostFindingComment command) =>
        scenario.ExecuteAsync<IFindingCommentService, FindingCommentReceipt>((service, token) => service.PostAsync(command, token));

    private static Task<ReviewsScenario> CreateAsync(CommentProviderProbe probe) => ReviewsScenario.CreateAsync((services, _) =>
    {
        services.AddSingleton<IPullRequestCommentService>(probe);
        services.AddSingleton<IGitOriginQueryService>(probe);
    });

    private static async Task<string> RegisterAsync(ReviewsScenario scenario, string provider, bool withPull = true)
    {
        PullRequestPayload? pull = withPull ? new(new(provider, "organization", "repository"), 42, null, null,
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
        public Task<string> GetOriginAsync(string? checkoutPath, CancellationToken cancellationToken) =>
            Task.FromResult("origin:" + Provider);
        public Task<CommentReferenceDto> PostAsync(string origin, PullRequestLocatorDto identity, string content, CommentAnchorDto? anchor, CancellationToken cancellationToken)
        {
            Posts.Add((origin, identity, content, anchor));
            AfterDispatch?.Invoke();
            return Failure is { } failure ? Task.FromException<CommentReferenceDto>(failure)
                : Task.FromResult(new CommentReferenceDto(identity, anchor is null ? CommentKind.General : CommentKind.File, "comment-7", "thread-10"));
        }
        public Task<CommentReferenceDto> ReplyAsync(string origin, CommentReferenceDto target, string content, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task EditAsync(string origin, CommentReferenceDto target, string content, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task DeleteAsync(string origin, CommentReferenceDto target, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
