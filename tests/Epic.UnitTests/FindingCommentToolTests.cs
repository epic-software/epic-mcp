using Epic.Mcp;
using Epic.Modules.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Comments;
using Epic.Testing;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Epic.UnitTests;

[Trait("Requirement", "finding-comment-publication")]
public sealed class FindingCommentToolTests
{
    /// <summary>
    /// The registered app tool must preserve explicit scope, text, source coordinates and cancellation through the application boundary.
    /// </summary>
    [Fact]
    public async Task PostComment_RegisteredTool_ForwardsExactIntentAndRequiresWritePermission()
    {
        using var caller = new CancellationTokenSource();
        var probe = new Probe();
        var authorization = new Authorization();
        var command = new PostFindingComment(Guid.NewGuid(), "finding", "revision", Guid.NewGuid(), "Exact **text**\r\n\r\nEvidence.", new("src/file.cs", 3, 5, "head"));

        CallToolResult result = await InvokeAsync(command, probe, authorization, caller.Token);

        Assert.Equal(command, probe.Command);
        Assert.Equal(caller.Token, probe.Token);
        Assert.Equal(new[] { "workspace.write", "reviews.publish" }, authorization.Actions);
        Assert.Equal("Posted", result.StructuredContent!.Value.GetProperty("status").GetString());
        Assert.Equal(command.OperationKey, result.StructuredContent.Value.GetProperty("operationKey").GetGuid());
        Assert.Equal(command.Body, result.StructuredContent.Value.GetProperty("body").GetString());
        Assert.Equal(3, result.StructuredContent.Value.GetProperty("placement").GetProperty("startLine").GetInt32());
    }

    /// <summary>
    /// Denied Workspace or Reviews write authority must stop before the publication service is called.
    /// </summary>
    [Theory]
    [InlineData("workspace.write")]
    [InlineData("reviews.publish")]
    public async Task PostComment_DeniedPermission_DoesNotPublish(string denied)
    {
        var probe = new Probe();
        var authorization = new Authorization { Denied = denied };
        var command = new PostFindingComment(Guid.NewGuid(), "finding", "revision", Guid.NewGuid(), "Body");

        CallToolResult result = await InvokeAsync(command, probe, authorization, TestContext.Current.CancellationToken);

        Assert.True(result.IsError);
        Assert.Equal("Reviews access is not authorized.", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
        Assert.Null(probe.Command);
    }

    /// <summary>
    /// Registering local Findings must not grant external publication.
    /// </summary>
    [Fact]
    public async Task PostComment_RegisterOnlyPermission_DoesNotPublish()
    {
        var probe = new Probe();
        var authorization = new Authorization { Denied = "reviews.publish" };
        var command = new PostFindingComment(Guid.NewGuid(), "finding", "revision", Guid.NewGuid(), "Body");

        CallToolResult result = await InvokeAsync(command, probe, authorization, TestContext.Current.CancellationToken);

        Assert.True(result.IsError);
        Assert.Contains("reviews.publish", authorization.Actions);
        Assert.DoesNotContain("reviews.register", authorization.Actions);
        Assert.Null(probe.Command);
    }

    private static Task<CallToolResult> InvokeAsync(PostFindingComment command, Probe probe, Authorization authorization, CancellationToken token)
    {
        var module = new ReviewsModule();
        module.AttachToApp("ui://test/workspace");
        return RegisteredTools.InvokeAsync(module, services =>
        {
            services.AddSingleton<IFindingCommentService>(probe);
            services.AddSingleton<IFindingIssueService>(probe);
            services.AddSingleton<IReviewQueryService>(probe);
            services.AddSingleton<IFlagDecisionService>(probe);
            services.AddSingleton<IDecisionActor>(new Actor());
            services.AddSingleton<ICapabilityAuthorization>(authorization);
        }, "reviews_finding_comment_post", new { command.WorkspaceId, command.FindingId, command.RevisionId, command.OperationKey, command.Body, command.Placement }, token);
    }

    private sealed class Actor : IDecisionActor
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
        public Task<FindingIssueTarget> GetTargetAsync(Guid workspaceId, string findingId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FindingIssueReceipt> OpenAsync(OpenFindingIssue command, CancellationToken cancellationToken) => throw new NotSupportedException();
        internal PostFindingComment? Command { get; private set; }
        internal CancellationToken Token { get; private set; }
        public Task<FindingCommentReceipt> PostAsync(PostFindingComment command, CancellationToken cancellationToken)
        {
            Command = command;
            Token = cancellationToken;
            return Task.FromResult(new FindingCommentReceipt(command.OperationKey, command.FindingId, command.RevisionId, command.Body,
                command.Placement, FindingCommentStatus.Posted, null, null, DateTimeOffset.UnixEpoch));
        }
        public Task<ReviewSnapshot> ReadAsync(ReviewQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FindingDetail?> FindFindingAsync(Guid workspaceId, string findingId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FlagDetail?> FindFlagAsync(Guid workspaceId, string flagId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FlagDecisionReceipt> DecideAsync(DecideFlag command, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
