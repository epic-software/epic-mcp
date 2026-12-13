using Epic.Mcp;
using Epic.Modules.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.Issues;
using Epic.Testing;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

namespace Epic.UnitTests;

/// <summary>
/// Checks finding comment publication forwarding and permission handling with controlled services.
/// </summary>
[Property("Requirement", "finding-comment-publication")]
public sealed class FindingCommentToolTests
{
    private ReviewsModule Sut { get; } = new(NoDatabase.Path);

    /// <summary>
    /// The registered app tool must preserve explicit scope, text, source coordinates and cancellation through the application boundary.
    /// </summary>
    [Test]
    public async Task PostComment_RegisteredTool_ForwardsExactIntentAndRequiresWritePermission()
    {
        // Arrange
        using var caller = new CancellationTokenSource();
        var probe = new Probe();
        var authorization = new Authorization();
        var command = new PostFindingComment(new Guid("10000000-0000-0000-0000-000000000010"), "finding", "revision", new Guid("10000000-0000-0000-0000-000000000043"), "Exact **text**\r\n\r\nEvidence.", new("src/file.cs", 3, 5, "head"));

        // Act
        CallToolResult result = await InvokeAsync(command, probe, authorization, caller.Token);

        // Assert
        await WebPayload.MatchAsync("reviews_finding_comment_post", "posted", result, caller.Token);
        await Assert.That(probe.Command).IsEqualTo(command);
        await Assert.That(probe.Token).IsEqualTo(caller.Token);
        await Assert.That(authorization.Actions).IsEquivalentTo(new[] { "workspace.write", "reviews.publish" }, CollectionOrdering.Matching);
        await Assert.That(result.StructuredContent!.Value.GetProperty("status").GetString()).IsEqualTo("Posted");
        await Assert.That(result.StructuredContent.Value.GetProperty("operationKey").GetGuid()).IsEqualTo(command.OperationKey);
        await Assert.That(result.StructuredContent.Value.GetProperty("body").GetString()).IsEqualTo(command.Body);
        await Assert.That(result.StructuredContent.Value.GetProperty("placement").GetProperty("startLine").GetInt32()).IsEqualTo(3);
    }

    /// <summary>
    /// Denied Workspace or Reviews write authority must stop before the publication service is called.
    /// </summary>
    [Test]
    [Arguments("workspace.write")]
    [Arguments("reviews.publish")]
    public async Task PostComment_DeniedPermission_DoesNotPublish(string denied, CancellationToken cancellationToken)
    {
        // Arrange
        var probe = new Probe();
        var authorization = new Authorization { Denied = denied };
        var command = new PostFindingComment(Guid.NewGuid(), "finding", "revision", Guid.NewGuid(), "Body");

        // Act
        CallToolResult result = await InvokeAsync(command, probe, authorization, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(((await Assert.That(result.Content.Single()).IsTypeOf<TextContentBlock>())!).Text).IsEqualTo("Reviews access is not authorized.");
        await Assert.That(probe.Command).IsNull();
    }

    /// <summary>
    /// Registering local Findings must not grant external publication.
    /// </summary>
    [Test]
    public async Task PostComment_RegisterOnlyPermission_DoesNotPublish(CancellationToken cancellationToken)
    {
        // Arrange
        var probe = new Probe();
        var authorization = new Authorization { Denied = "reviews.publish" };
        var command = new PostFindingComment(Guid.NewGuid(), "finding", "revision", Guid.NewGuid(), "Body");

        // Act
        CallToolResult result = await InvokeAsync(command, probe, authorization, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(authorization.Actions).Contains("reviews.publish");
        await Assert.That(authorization.Actions).DoesNotContain("reviews.register");
        await Assert.That(probe.Command).IsNull();
    }

    private Task<CallToolResult> InvokeAsync(PostFindingComment command, Probe probe, Authorization authorization, CancellationToken token)
    {
        ReviewsModule module = Sut;
        module.AttachToApp("ui://test/workspace");
        return RegisteredTools.InvokeAsync(module, services =>
        {
            services.AddSingleton<IFindingCommentService>(probe);
            services.AddSingleton<IFindingIssueService>(probe);
            services.AddSingleton<IReviewQueryService>(probe);
            services.AddSingleton<IFlagDecisionService>(probe);
            services.AddSingleton<IHostActor>(new Actor());
            services.AddSingleton<ICapabilityAuthorization>(authorization);
        }, "reviews_finding_comment_post", new { command.WorkspaceId, command.FindingId, command.RevisionId, command.OperationKey, command.Body, command.Placement }, token);
    }

    private sealed class Actor : IHostActor
    {
        public string Name => "Test reviewer";
    }

    private sealed class Authorization : ICapabilityAuthorization
    {
        internal string? Denied { get; init; }
        internal List<string> Actions { get; } = [];
        public bool Allows(string action) => action != Denied;
        public void Demand(string action)
        {
            Actions.Add(action);
            if (!Allows(action))
            {
                throw new CapabilityDeniedException(action);
            }
        }
    }

    private sealed class Probe : IFindingCommentService, IFindingIssueService, IReviewQueryService, IFlagDecisionService
    {
        public Task<FindingIssueTarget> GetTargetAsync(Guid workspaceId, string findingId, CancellationToken cancellationToken,
            string? expectedRepositoryId = null, RepositoryVisibility? expectedVisibility = null) => throw new NotSupportedException();
        public Task<FindingIssueReceipt> OpenAsync(OpenFindingIssue command, CancellationToken cancellationToken) => throw new NotSupportedException();
        internal PostFindingComment? Command { get; private set; }
        internal CancellationToken Token { get; private set; }
        public Task<FindingCommentReceipt> PostAsync(PostFindingComment command, CancellationToken cancellationToken)
        {
            Command = command;
            Token = cancellationToken;
            CommentReferenceDto comment = new(new(new("github", "https://github.com/acme", "42"), "number:17"),
                CommentKind.File, "comment-42", null);
            return Task.FromResult(new FindingCommentReceipt(command.OperationKey, command.FindingId, command.RevisionId, command.Body,
                command.Placement, FindingCommentStatus.Posted, comment, null, DateTimeOffset.UnixEpoch));
        }
        public Task<ReviewSnapshot> ReadAsync(ReviewQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FindingDetail?> FindFindingAsync(Guid workspaceId, string findingId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FlagDetail?> FindFlagAsync(Guid workspaceId, string flagId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FlagDecisionReceipt> DecideAsync(DecideFlag command, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
