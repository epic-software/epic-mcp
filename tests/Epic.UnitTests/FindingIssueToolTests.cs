using Epic.Mcp;
using Epic.Modules.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Issues;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Epic.UnitTests;

[Trait("Requirement", "finding-issue-publication")]
public sealed class FindingIssueToolTests
{
    /// <summary>
    /// The registered app tool must carry scope, exact title and text, the confirmed visibility and
    /// cancellation through the application boundary, and demand the publish capability.
    /// </summary>
    [Fact]
    public async Task OpenIssue_RegisteredTool_ForwardsExactIntentAndRequiresPublishPermission()
    {
        using var caller = new CancellationTokenSource();
        var probe = new Probe();
        var authorization = new Authorization();
        var command = new OpenFindingIssue(Guid.NewGuid(), "finding", "revision", Guid.NewGuid(), "Exact title",
            "Exact **text**\r\n\r\nEvidence.", RepositoryVisibility.Internal);

        CallToolResult result = await InvokeAsync("reviews_finding_issue_open", Arguments(command), probe, authorization, caller.Token);

        Assert.Equal(command, probe.Command);
        Assert.Equal(caller.Token, probe.Token);
        Assert.Equal(new[] { "workspace.write", "reviews.publish" }, authorization.Actions);
        Assert.Equal("Opened", result.StructuredContent!.Value.GetProperty("status").GetString());
        Assert.Equal("Internal", result.StructuredContent.Value.GetProperty("confirmedVisibility").GetString());
        Assert.Equal(command.Title, result.StructuredContent.Value.GetProperty("title").GetString());
        Assert.Equal(command.Body, result.StructuredContent.Value.GetProperty("body").GetString());
        Assert.Equal(55, result.StructuredContent.Value.GetProperty("issue").GetProperty("number").GetInt64());
        Assert.Equal("https://github.com/acme/repo/issues/55", result.StructuredContent.Value.GetProperty("issue").GetProperty("webUrl").GetString());
    }

    /// <summary>
    /// Denied Workspace or Reviews write authority must stop before the use case is called. Registering local
    /// Findings grants no publication.
    /// </summary>
    [Theory]
    [InlineData("workspace.write")]
    [InlineData("reviews.publish")]
    public async Task OpenIssue_DeniedPermission_DoesNotOpen(string denied)
    {
        var probe = new Probe();
        var authorization = new Authorization { Denied = denied };
        var command = new OpenFindingIssue(Guid.NewGuid(), "finding", "revision", Guid.NewGuid(), "Title", "Body", RepositoryVisibility.Private);

        CallToolResult result = await InvokeAsync("reviews_finding_issue_open", Arguments(command), probe, authorization, TestContext.Current.CancellationToken);

        Assert.True(result.IsError);
        Assert.Equal("Reviews access is not authorized.", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
        Assert.DoesNotContain("reviews.register", authorization.Actions);
        Assert.Null(probe.Command);
    }

    /// <summary>
    /// Reading where the issue goes needs read capabilities only and answers with the repository and its readers.
    /// </summary>
    [Fact]
    public async Task IssueTarget_RegisteredTool_RequiresPublishPermissionsAndReportsTheAudience()
    {
        var probe = new Probe();
        var authorization = new Authorization();
        var workspace = Guid.NewGuid();

        CallToolResult result = await InvokeAsync("reviews_finding_issue_target", new { workspaceId = workspace, findingId = "finding" },
            probe, authorization, TestContext.Current.CancellationToken);

        Assert.Equal((workspace, "finding"), probe.TargetRead);
        Assert.Equal(new[] { "workspace.write", "reviews.publish" }, authorization.Actions);
        Assert.Equal("Repository", result.StructuredContent!.Value.GetProperty("repositoryName").GetString());
        Assert.Equal("Public", result.StructuredContent.Value.GetProperty("visibility").GetString());
        Assert.True(result.StructuredContent.Value.GetProperty("acceptsIssues").GetBoolean());
        Assert.Equal("https://github.com/acme/repo", result.StructuredContent.Value.GetProperty("webUrl").GetString());
        Assert.Null(probe.Command);
    }

    /// <summary>
    /// A provider that cannot open issues is reported with the connector's own sentence, as an error result.
    /// </summary>
    [Fact]
    public async Task IssueTarget_ProviderThatCannotOpenIssues_AnswersWithItsMessageAsAnError()
    {
        var probe = new Probe
        {
            Failure = new PullRequestAccessException("Opening issues is not available for the provider of this checkout.",
                PullRequestFailureKind.UnsupportedOperation)
        };

        CallToolResult result = await InvokeAsync("reviews_finding_issue_target", new { workspaceId = Guid.NewGuid(), findingId = "finding" },
            probe, new Authorization(), TestContext.Current.CancellationToken);

        Assert.True(result.IsError);
        Assert.Equal("Opening issues is not available for the provider of this checkout.",
            Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }

    private static object Arguments(OpenFindingIssue command) =>
        new { command.WorkspaceId, command.FindingId, command.RevisionId, command.OperationKey, command.Title, command.Body, command.ConfirmedVisibility };

    private static Task<CallToolResult> InvokeAsync(string tool, object arguments, Probe probe, Authorization authorization, CancellationToken token)
    {
        var module = new ReviewsModule();
        module.AttachToApp("ui://test/workspace");
        return RegisteredTools.InvokeAsync(module, services =>
        {
            services.AddSingleton<IFindingIssueService>(probe);
            services.AddSingleton<IFindingCommentService>(probe);
            services.AddSingleton<IReviewQueryService>(probe);
            services.AddSingleton<IFlagDecisionService>(probe);
            services.AddSingleton<IDecisionActor>(new Actor());
            services.AddSingleton<ICapabilityAuthorization>(authorization);
        }, tool, arguments, token);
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

    private sealed class Probe : IFindingIssueService, IFindingCommentService, IReviewQueryService, IFlagDecisionService
    {
        private static readonly ProviderRepositoryDto s_repository = new("github", "https://github.com/acme", "42");

        internal OpenFindingIssue? Command { get; private set; }
        internal (Guid Workspace, string Finding)? TargetRead { get; private set; }
        internal CancellationToken Token { get; private set; }
        internal Exception? Failure { get; init; }

        public Task<FindingIssueTarget> GetTargetAsync(Guid workspaceId, string findingId, CancellationToken cancellationToken)
        {
            TargetRead = (workspaceId, findingId);
            return Failure is { } failure
                ? Task.FromException<FindingIssueTarget>(failure)
                : Task.FromResult(new FindingIssueTarget("Repository", new Uri("https://github.com/acme/repo"), RepositoryVisibility.Public, true));
        }

        public Task<FindingIssueReceipt> OpenAsync(OpenFindingIssue command, CancellationToken cancellationToken)
        {
            Command = command;
            Token = cancellationToken;
            return Task.FromResult(new FindingIssueReceipt(command.OperationKey, command.FindingId, command.RevisionId, command.Title, command.Body,
                command.ConfirmedVisibility, FindingIssueStatus.Opened,
                new IssueReferenceDto(s_repository, 55, "6430608264", new Uri("https://github.com/acme/repo/issues/55")), null, DateTimeOffset.UnixEpoch));
        }

        public Task<FindingCommentReceipt> PostAsync(PostFindingComment command, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<ReviewSnapshot> ReadAsync(ReviewQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FindingDetail?> FindFindingAsync(Guid workspaceId, string findingId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FlagDetail?> FindFlagAsync(Guid workspaceId, string flagId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FlagDecisionReceipt> DecideAsync(DecideFlag command, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
