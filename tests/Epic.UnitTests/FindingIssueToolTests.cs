using Epic.Mcp;
using Epic.Modules.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Issues;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

namespace Epic.UnitTests;

/// <summary>
/// Checks finding issue target and publication forwarding with controlled services.
/// </summary>
[Property("Requirement", "finding-issue-publication")]
public sealed class FindingIssueToolTests
{
    private ReviewsModule Sut { get; } = new(NoDatabase.Path);

    /// <summary>
    /// The registered app tool must carry scope, exact title and text, the confirmed visibility and
    /// cancellation through the application boundary, and demand the publish capability.
    /// </summary>
    [Test]
    public async Task OpenIssue_RegisteredTool_ForwardsExactIntentAndRequiresPublishPermission()
    {
        // Arrange
        using var caller = new CancellationTokenSource();
        var probe = new Probe();
        var authorization = new Authorization();
        var command = new OpenFindingIssue(new Guid("10000000-0000-0000-0000-000000000010"), "finding", "revision", new Guid("10000000-0000-0000-0000-000000000042"), "Exact title",
            "Exact **text**\r\n\r\nEvidence.", RepositoryVisibility.Internal, "1442702952");

        // Act
        CallToolResult result = await InvokeAsync("reviews_finding_issue_open", Arguments(command), probe, authorization, caller.Token);

        // Assert
        await WebPayload.MatchAsync("reviews_finding_issue_open", "opened", result, caller.Token);
        await Assert.That(probe.Command).IsEqualTo(command);
        await Assert.That(probe.Token).IsEqualTo(caller.Token);
        await Assert.That(authorization.Actions).IsEquivalentTo(new[] { "workspace.write", "reviews.publish" }, CollectionOrdering.Matching);
        await Assert.That(result.StructuredContent!.Value.GetProperty("status").GetString()).IsEqualTo("Opened");
        await Assert.That(result.StructuredContent.Value.GetProperty("confirmedVisibility").GetString()).IsEqualTo("Internal");
        await Assert.That(result.StructuredContent.Value.GetProperty("title").GetString()).IsEqualTo(command.Title);
        await Assert.That(result.StructuredContent.Value.GetProperty("body").GetString()).IsEqualTo(command.Body);
        await Assert.That(result.StructuredContent.Value.GetProperty("issue").GetProperty("number").GetInt64()).IsEqualTo(55);
        await Assert.That(result.StructuredContent.Value.GetProperty("issue").GetProperty("webUrl").GetString()).IsEqualTo("https://github.com/acme/repo/issues/55");
    }

    /// <summary>
    /// Denied Workspace or Reviews write authority must stop before the use case is called. Registering local
    /// Findings grants no publication.
    /// </summary>
    [Test]
    [Arguments("workspace.write")]
    [Arguments("reviews.publish")]
    public async Task OpenIssue_DeniedPermission_DoesNotOpen(string denied, CancellationToken cancellationToken)
    {
        // Arrange
        var probe = new Probe();
        var authorization = new Authorization { Denied = denied };
        var command = new OpenFindingIssue(Guid.NewGuid(), "finding", "revision", Guid.NewGuid(), "Title", "Body", RepositoryVisibility.Private, "1442702952");

        // Act
        CallToolResult result = await InvokeAsync("reviews_finding_issue_open", Arguments(command), probe, authorization, cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(((await Assert.That(result.Content.Single()).IsTypeOf<TextContentBlock>())!).Text).IsEqualTo("Reviews access is not authorized.");
        await Assert.That(authorization.Actions).DoesNotContain("reviews.register");
        await Assert.That(probe.Command).IsNull();
    }

    /// <summary>
    /// Verification can save a link, so it requires publish permission and forwards the retry's saved destination when supplied.
    /// </summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task IssueTarget_RegisteredTool_RequiresPublishPermissionsAndReportsTheAudience(bool retry, CancellationToken cancellationToken)
    {
        // Arrange
        var probe = new Probe();
        var authorization = new Authorization();
        var workspace = Guid.NewGuid();

        // Act
        object arguments = retry
            ? new { workspaceId = workspace, findingId = "finding", expectedRepositoryId = "1442702952", expectedVisibility = "Public" }
            : new { workspaceId = workspace, findingId = "finding" };
        CallToolResult result = await InvokeAsync("reviews_finding_issue_target", arguments, probe, authorization, cancellationToken);

        // Assert
        await WebPayload.MatchAsync("reviews_finding_issue_target", "available", result, cancellationToken);
        await Assert.That(probe.TargetRead).IsEqualTo((workspace, "finding"));
        (string? RepositoryId, RepositoryVisibility? Visibility) expected = retry ? ("1442702952", RepositoryVisibility.Public) : (null, null);
        await Assert.That(probe.RetryTarget).IsEqualTo(expected);
        await Assert.That(authorization.Actions).IsEquivalentTo(new[] { "workspace.write", "reviews.publish" }, CollectionOrdering.Matching);
        await Assert.That(result.StructuredContent!.Value.GetProperty("repositoryName").GetString()).IsEqualTo("Repository");
        await Assert.That(result.StructuredContent.Value.GetProperty("visibility").GetString()).IsEqualTo("Public");
        await Assert.That(result.StructuredContent.Value.GetProperty("acceptsIssues").GetBoolean()).IsTrue();
        await Assert.That(result.StructuredContent.Value.GetProperty("webUrl").GetString()).IsEqualTo("https://github.com/acme/repo");
        await Assert.That(probe.Command).IsNull();
    }

    /// <summary>
    /// A provider that cannot open issues is reported with the connector's own sentence, as an error result.
    /// </summary>
    [Test]
    public async Task IssueTarget_ProviderThatCannotOpenIssues_AnswersWithItsMessageAsAnError(CancellationToken cancellationToken)
    {
        // Arrange
        var probe = new Probe
        {
            Failure = new PullRequestAccessException("Opening issues is not available for the provider of this checkout.",
                PullRequestFailureKind.UnsupportedOperation)
        };

        // Act
        CallToolResult result = await InvokeAsync("reviews_finding_issue_target", new { workspaceId = Guid.NewGuid(), findingId = "finding" },
            probe, new Authorization(), cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(((await Assert.That(result.Content.Single()).IsTypeOf<TextContentBlock>())!).Text).IsEqualTo("Opening issues is not available for the provider of this checkout.");
    }

    private static object Arguments(OpenFindingIssue command) =>
        new
        {
            command.WorkspaceId,
            command.FindingId,
            command.RevisionId,
            command.OperationKey,
            command.Title,
            command.Body,
            command.ConfirmedVisibility,
            command.ConfirmedRepositoryId
        };

    private Task<CallToolResult> InvokeAsync(string tool, object arguments, Probe probe, Authorization authorization, CancellationToken token)
    {
        ReviewsModule module = Sut;
        module.AttachToApp("ui://test/workspace");
        return RegisteredTools.InvokeAsync(module, services =>
        {
            services.AddSingleton<IFindingIssueService>(probe);
            services.AddSingleton<IFindingCommentService>(probe);
            services.AddSingleton<IReviewQueryService>(probe);
            services.AddSingleton<IFlagDecisionService>(probe);
            services.AddSingleton<IHostActor>(new Actor());
            services.AddSingleton<ICapabilityAuthorization>(authorization);
        }, tool, arguments, token);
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

    private sealed class Probe : IFindingIssueService, IFindingCommentService, IReviewQueryService, IFlagDecisionService
    {
        private static readonly ProviderRepositoryDto s_repository = new("github", "https://github.com/acme", "42");

        internal OpenFindingIssue? Command { get; private set; }
        internal (Guid Workspace, string Finding)? TargetRead { get; private set; }
        internal (string? RepositoryId, RepositoryVisibility? Visibility) RetryTarget { get; private set; }
        internal CancellationToken Token { get; private set; }
        internal Exception? Failure { get; set; }

        public Task<FindingIssueTarget> GetTargetAsync(Guid workspaceId, string findingId, CancellationToken cancellationToken,
            string? expectedRepositoryId = null, RepositoryVisibility? expectedVisibility = null)
        {
            TargetRead = (workspaceId, findingId);
            RetryTarget = (expectedRepositoryId, expectedVisibility);
            return Failure is { } failure
                ? Task.FromException<FindingIssueTarget>(failure)
                : Task.FromResult(new FindingIssueTarget("Repository", new Uri("https://github.com/acme/repo"), RepositoryVisibility.Public, true, "1442702952"));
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
