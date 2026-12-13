using System.Text.Json;
using Epic.Mcp;
using Epic.Modules.Reviews;
using Epic.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Contracts.Issues;
using Epic.Testing;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace Epic.UnitTests;

/// <summary>
/// Every Reviews tool reports the same business failures in the same words, and nothing else.
/// </summary>
[Property("Boundary", "Unit")]
[Property("Requirement", "reviews-tool-failures")]
public sealed class ReviewsToolFailureTests
{
    private ReviewsModule Sut { get; } = new(NoDatabase.Path);

    private const string FlagMessage = "Flag registration outcome is uncertain. Retry with the same Flag ID.";
    private static readonly Guid Workspace = new("10000000-0000-0000-0000-0000000000bb");

    public static IEnumerable<Func<(Exception, ModuleFailure, string)>> BusinessFailures() =>
    [
        () => (new ReviewValidationException("Choose a repository registered in the selected workspace."), ModuleFailure.Validation, "Choose a repository registered in the selected workspace."),
        () => (new ReviewNotFoundException("The Finding is unavailable in this workspace."), ModuleFailure.NotFound, "The Finding is unavailable in this workspace."),
        () => (new FlagNotFoundException("flag-1"), ModuleFailure.NotFound, "Flag 'flag-1' does not exist in the selected workspace."),
        () => (new ReviewConflictException("This Flag ID already belongs to a different registration."), ModuleFailure.Conflict, "This Flag ID already belongs to a different registration."),
        () => (new FlagDecisionConflictException("flag-1"), ModuleFailure.Conflict, "Flag 'flag-1' already has a different decision."),
        () => (new ReviewStorageException(ReviewStorageFailure.Unavailable, "The review store is unavailable or contains invalid data.", new IOException("disk")), ModuleFailure.Unavailable, "MOD101: The review store is unavailable or contains invalid data."),
        () => (new ReviewStorageException(ReviewStorageFailure.OutcomeUnknown, FlagMessage, new IOException("disk")), ModuleFailure.OutcomeUnknown, "MOD102: " + FlagMessage)
    ];

    /// <summary>
    /// A Flag registration whose commit outcome is unknown tells the caller to retry with the Flag ID and states an unknown outcome.
    /// </summary>
    [Test]
    public async Task FlagsRegister_UncertainCommit_TellsTheCallerToRetryWithTheFlagIdentity()
    {
        // Arrange
        var failure = new ReviewStorageException(ReviewStorageFailure.OutcomeUnknown, FlagMessage, new IOException("disk"));

        // Act
        CallToolResult result = await RegisterFlagAsync(failure);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        string text = ((await Assert.That(result.Content.Single()).IsTypeOf<TextContentBlock>())!).Text;
        await Assert.That(text).IsEqualTo("MOD102: " + FlagMessage);
        await Assert.That(text).DoesNotContain("operation key", StringComparison.OrdinalIgnoreCase);
        await Assert.That(ToolResults.WriteOutcomeOf(result)).IsEqualTo(WriteOutcome.Unknown);
        await Assert.That(result.StructuredContent).IsNull();
    }

    /// <summary>
    /// Flag registration reports each business failure in its own words with the write outcome it settles.
    /// </summary>
    [Test]
    [MethodDataSource(nameof(BusinessFailures))]
    public async Task FlagsRegister_BusinessFailure_ReturnsItsOwnMessage(Exception failure, ModuleFailure expected, string message)
    {
        // Arrange

        // Act
        CallToolResult result = await RegisterFlagAsync(failure);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(((await Assert.That(result.Content.Single()).IsTypeOf<TextContentBlock>())!).Text).IsEqualTo(message);
        await Assert.That(ToolResults.WriteOutcomeOf(result)).IsEqualTo(expected == ModuleFailure.OutcomeUnknown ? WriteOutcome.Unknown : WriteOutcome.Rejected);
    }

    [Test]
    [MethodDataSource(nameof(BusinessFailures))]
    public async Task ResultTool_BusinessFailure_ReturnsTheSameMessageAsATypedTool(Exception failure, ModuleFailure expected, string message)
    {
        // Arrange

        // Act
        CallToolResult result = await DecideFlagAsync(failure, new Authorization());

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(((await Assert.That(result.Content.Single()).IsTypeOf<TextContentBlock>())!).Text).IsEqualTo(message);
        await Assert.That(ToolResults.WriteOutcomeOf(result)).IsEqualTo(expected == ModuleFailure.OutcomeUnknown ? WriteOutcome.Unknown : WriteOutcome.Rejected);
    }

    /// <summary>
    /// Verifies a read-side store failure retains its classification without claiming a write outcome.
    /// </summary>
    [Test]
    public async Task ReadTool_UnavailableStorageOmitsTheWriteOutcome()
    {
        ReviewStorageException failure = new(ReviewStorageFailure.Unavailable, "Reviews storage is unavailable.", new IOException("disk"));
        ReviewsModule module = Sut;
        module.AttachToApp("ui://test/workspace");
        CallToolResult result = await RegisteredTools.InvokeAsync(module, services =>
        {
            services.AddSingleton<IFlagDecisionService>(new Decisions(null));
            services.AddSingleton<IReviewQueryService>(new Unused(failure));
            services.AddSingleton<IFindingCommentService>(new Unused());
            services.AddSingleton<IFindingIssueService>(new Unused());
            services.AddSingleton<IHostActor>(new Actor());
            services.AddSingleton<ICapabilityAuthorization>(new Authorization());
        }, "reviews_findings_list", new { workspaceId = Workspace }, TestContext.Current!.Execution.CancellationToken);

        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.StructuredContent).IsNull();
        await Assert.That(ToolResults.WriteOutcomeOf(result)).IsNull();
        await Assert.That(((TextContentBlock)result.Content.Single()).Text).IsEqualTo("MOD101: Reviews storage is unavailable.");
    }

    [Test]
    public async Task FlagsRegister_ProgrammingError_IsNotReportedAsInvalidInput()
    {
        // Arrange
        var bug = new ArgumentNullException("source", "internal detail");

        // Act
        Func<Task> act = () => RegisterFlagAsync(bug);

        // Assert
        ArgumentNullException error = (await Assert.That(act).ThrowsExactly<ArgumentNullException>())!;

        await Assert.That(error).IsSameReferenceAs(bug);
    }

    [Test]
    public async Task ResultTool_ProgrammingError_IsNotReportedAsInvalidInput()
    {
        // Arrange
        var bug = new ArgumentException("internal detail");

        // Act
        Func<Task> act = () => DecideFlagAsync(bug, new Authorization());

        // Assert
        ArgumentException error = (await Assert.That(act).ThrowsExactly<ArgumentException>())!;

        await Assert.That(error).IsSameReferenceAs(bug);
    }

    [Test]
    public async Task ResultTool_Cancellation_Propagates()
    {
        // Arrange

        // Act
        Func<Task> act = () => DecideFlagAsync(new OperationCanceledException(), new Authorization());

        // Assert
        await Assert.That(act).ThrowsExactly<OperationCanceledException>();
    }

    [Test]
    public async Task DeniedCapability_IsReportedInTheSameWordsByBothKindsOfTool()
    {
        // Arrange
        var denied = new Authorization { Denied = "reviews.register" };

        // Act
        CallToolResult registered = await RegisterFlagAsync(new InvalidOperationException("must not run"), denied);

        // Assert
        CallToolResult result = await DecideFlagAsync(new InvalidOperationException("must not run"), denied);

        await Assert.That(((await Assert.That(registered.Content.Single()).IsTypeOf<TextContentBlock>())!).Text).IsEqualTo("Reviews access is not authorized.");
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(((await Assert.That(result.Content.Single()).IsTypeOf<TextContentBlock>())!).Text).IsEqualTo("Reviews access is not authorized.");
        await Assert.That(ToolResults.WriteOutcomeOf(result)).IsEqualTo(WriteOutcome.Rejected);
        await Assert.That(ToolResults.WriteOutcomeOf(registered)).IsEqualTo(WriteOutcome.Rejected);
    }

    /// <summary>
    /// A spent publishing budget refuses a comment before the use case runs and states that nothing was published,
    /// so the app knows a retry with the same arguments is safe.
    /// </summary>
    [Test]
    public async Task PostComment_PublishingBudgetSpent_IsRejectedWithTheWaitAndNothingIsPosted()
    {
        // Arrange
        var comments = new Unused();
        var authorization = new Authorization { Exhausted = new PublishBudgetExceededException(TimeSpan.FromSeconds(30)) };

        // Act
        CallToolResult result = await PostCommentAsync(comments, authorization);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(((await Assert.That(result.Content.Single()).IsTypeOf<TextContentBlock>())!).Text)
            .IsEqualTo("Publishing limit reached. Nothing was published. Wait 30 seconds, then repeat the call with the same arguments.");
        await Assert.That(ToolResults.WriteOutcomeOf(result)).IsEqualTo(WriteOutcome.Rejected);
        await Assert.That(comments.Posts).IsEqualTo(0);
    }

    /// <summary>
    /// A spent operation budget is a refusal before anything ran, stated as a rejected write with the budget's own text.
    /// </summary>
    [Test]
    public async Task PostComment_OperationBudgetSpent_IsRejectedWithTheBudgetText()
    {
        // Arrange
        var comments = new Unused();
        var authorization = new Authorization { Exhausted = new OperationBudgetExceededException() };

        // Act
        CallToolResult result = await PostCommentAsync(comments, authorization);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(((await Assert.That(result.Content.Single()).IsTypeOf<TextContentBlock>())!).Text).IsEqualTo(OperationBudgetExceededException.Text);
        await Assert.That(ToolResults.WriteOutcomeOf(result)).IsEqualTo(WriteOutcome.Rejected);
        await Assert.That(comments.Posts).IsEqualTo(0);
    }

    [Test]
    public async Task DecideFlag_RecordsTheActorTheHostSupplies()
    {
        // Arrange
        var decisions = new Decisions(null);

        // Act
        CallToolResult result = await DecideFlagAsync(decisions, new Authorization());

        // Assert
        await Assert.That(result.IsError).IsNotEqualTo(true);
        await Assert.That(decisions.Command!.DecidedBy).IsEqualTo("Test reviewer");
        await Assert.That(decisions.Command.WorkspaceId).IsEqualTo(Workspace);
        await Assert.That(decisions.Command.Verdict).IsEqualTo(FlagVerdict.Dismissed);
        await Assert.That(decisions.Command.ExpectedRevisionId).IsEqualTo("reviewed-revision");
    }

    [Test]
    [Arguments("reviews.read", "[]", "Invalid action input.")]
    [Arguments("reviews.read", "{}", "Action input requires the text property 'id'.")]
    [Arguments("reviews.read", """{"id":null}""", "Action input requires the text property 'id'.")]
    [Arguments("reviews.read", """{"id":7}""", "Action input property 'id' must be text.")]
    [Arguments("reviews.query", """{"text":7}""", "Action input property 'text' must be text.")]
    [Arguments("reviews.register", "null", "Invalid action input.")]
    [Arguments("reviews.register", """{"operationKey":7}""", "Action input is not a valid Finding registration.")]
    public async Task HttpAction_MalformedInput_IsReportedAsValidationWithoutReachingTheUseCase(string action, string json, string message, CancellationToken cancellationToken)
    {
        // Arrange
        var findings = new Findings();
        using ServiceProvider services = ActionServices(findings);
        using var input = JsonDocument.Parse(json);

        // Act
        ModuleResult<object?> result = await Actions(services).InvokeAsync(Capability(action), input.RootElement, cancellationToken);

        // Assert
        ModuleResult<object?>.Failed error = (await Assert.That(result).IsTypeOf<ModuleResult<object?>.Failed>())!;
        await Assert.That(error.Failure.Failure).IsEqualTo(ModuleFailure.Validation);
        await Assert.That(error.Failure.Message).IsEqualTo(message);
        await Assert.That(findings.Calls).IsEmpty();
    }

    [Test]
    [Arguments("{}", null)]
    [Arguments("""{"text":null}""", null)]
    [Arguments("""{"text":"queue"}""", "queue")]
    public async Task HttpAction_Query_PassesAnOptionalTextToTheUseCase(string json, string? expected, CancellationToken cancellationToken)
    {
        // Arrange
        var findings = new Findings();
        using ServiceProvider services = ActionServices(findings);
        using var input = JsonDocument.Parse(json);

        // Act
        ModuleResult<object?> result = await Actions(services).InvokeAsync(Capability("reviews.query"), input.RootElement, cancellationToken);

        // Assert
        await Assert.That(result).IsTypeOf<ModuleResult<object?>.Succeeded>();
        await Assert.That(findings.Calls).IsEquivalentTo(new[] { expected }, CollectionOrdering.Matching);
    }

    private static ModuleCapability Capability(string action) => new ReviewsModule(NoDatabase.Path).Capabilities.Single(item => item.Action == action);

    private static ServiceProvider ActionServices(Findings findings)
    {
        var services = new ServiceCollection();
        new ReviewsModule(NoDatabase.Path).ConfigureServices(services);
        // The last registration wins, so the action handler receives the recording use case.
        services.AddSingleton<IFindingService>(findings);
        services.AddSingleton<ICapabilityAuthorization>(new Authorization());
        return services.BuildServiceProvider();
    }

    private IModuleActions Actions(ServiceProvider services) =>
        services.GetServices<IModuleActions>().Single(actions => actions.ModuleId == ReviewsModule.ModuleId);

    private Task<CallToolResult> RegisterFlagAsync(Exception failure, Authorization? authorization = null)
    {
        var request = new RegisterFlag("flag-1", Workspace, Guid.NewGuid(), "Title", "Description", "Raiser", "4f8a2c17cfc14e1dad44cf103ebc2edc19c74207", new EvidencePayload(new("Author")), Branch: "main");
        return RegisteredTools.InvokeAsync(new ReviewsModule(NoDatabase.Path), services =>
        {
            services.AddSingleton<IFlagRegistrationService>(new Flags(failure));
            services.AddSingleton<ICapabilityAuthorization>(authorization ?? new Authorization());
        }, "reviews_flag_register", new { request }, TestContext.Current!.Execution.CancellationToken);
    }

    private Task<CallToolResult> PostCommentAsync(Unused comments, Authorization authorization)
    {
        ReviewsModule module = Sut;
        module.AttachToApp("ui://test/workspace");
        return RegisteredTools.InvokeAsync(module, services =>
        {
            services.AddSingleton<IFlagDecisionService>(new Decisions(null));
            services.AddSingleton<IReviewQueryService>(comments);
            services.AddSingleton<IFindingCommentService>(comments);
            services.AddSingleton<IFindingIssueService>(comments);
            services.AddSingleton<IHostActor>(new Actor());
            services.AddSingleton<ICapabilityAuthorization>(authorization);
        }, "reviews_finding_comment_post", new { workspaceId = Workspace, findingId = "finding-1", revisionId = "revision-1", operationKey = Guid.NewGuid(), body = "Comment" },
            TestContext.Current!.Execution.CancellationToken);
    }

    private Task<CallToolResult> DecideFlagAsync(Exception failure, Authorization authorization) =>
        DecideFlagAsync(new Decisions(failure), authorization);

    private Task<CallToolResult> DecideFlagAsync(Decisions decisions, Authorization authorization)
    {
        ReviewsModule module = Sut;
        module.AttachToApp("ui://test/workspace");
        return RegisteredTools.InvokeAsync(module, services =>
        {
            services.AddSingleton<IFlagDecisionService>(decisions);
            services.AddSingleton<IReviewQueryService>(new Unused());
            services.AddSingleton<IFindingCommentService>(new Unused());
            services.AddSingleton<IFindingIssueService>(new Unused());
            services.AddSingleton<IHostActor>(new Actor());
            services.AddSingleton<ICapabilityAuthorization>(authorization);
        }, "reviews_flag_decide", new { workspaceId = Workspace, flagId = "flag-1", expectedRevisionId = "reviewed-revision", verdict = "Dismissed" }, TestContext.Current!.Execution.CancellationToken);
    }

    private sealed class Flags(Exception failure) : IFlagRegistrationService
    {
        public Task<RegisteredFlag> RegisterAsync(RegisterFlag request, CancellationToken cancellationToken) => Task.FromException<RegisteredFlag>(failure);
        public Task<RegisteredFlag> ReviseAsync(ReviseFlag request, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class Findings : IFindingService
    {
        internal List<string?> Calls { get; } = [];

        public ValueTask<FindingResponse> RegisterAsync(RegisterFindingRequest request, CancellationToken cancellationToken)
        {
            Calls.Add(request.OperationKey);
            throw new NotSupportedException();
        }

        public ValueTask<FindingResponse> GetAsync(string id, CancellationToken cancellationToken)
        {
            Calls.Add(id);
            throw new ReviewNotFoundException($"Finding '{id}' does not exist.");
        }

        public ValueTask<IReadOnlyList<FindingResponse>> QueryAsync(string? text, CancellationToken cancellationToken)
        {
            Calls.Add(text);
            return ValueTask.FromResult<IReadOnlyList<FindingResponse>>([]);
        }
    }

    private sealed class Decisions(Exception? failure) : IFlagDecisionService
    {
        internal DecideFlag? Command { get; private set; }

        public Task<FlagDecisionReceipt> DecideAsync(DecideFlag command, CancellationToken cancellationToken)
        {
            Command = command;
            return failure is null
                ? Task.FromResult(new FlagDecisionReceipt(command.FlagId, command.Verdict, null, command.DecidedBy, DateTimeOffset.UnixEpoch))
                : Task.FromException<FlagDecisionReceipt>(failure);
        }
    }

    private sealed class Unused(ReviewStorageException? readFailure = null) : IReviewQueryService, IFindingCommentService, IFindingIssueService
    {
        internal int Posts { get; private set; }

        public Task<FindingIssueTarget> GetTargetAsync(Guid workspaceId, string findingId, CancellationToken cancellationToken,
            string? expectedRepositoryId = null, RepositoryVisibility? expectedVisibility = null) => throw new NotSupportedException();
        public Task<FindingIssueReceipt> OpenAsync(OpenFindingIssue command, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<ReviewSnapshot> ReadAsync(ReviewQuery query, CancellationToken cancellationToken) =>
            Task.FromException<ReviewSnapshot>(readFailure ?? throw new NotSupportedException());
        public Task<FindingDetail?> FindFindingAsync(Guid workspaceId, string findingId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FlagDetail?> FindFlagAsync(Guid workspaceId, string flagId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FindingCommentReceipt> PostAsync(PostFindingComment command, CancellationToken cancellationToken)
        {
            Posts++;
            throw new NotSupportedException();
        }
    }

    private sealed class Actor : IHostActor
    {
        public string Name => "Test reviewer";
    }

    private sealed class Authorization : ICapabilityAuthorization
    {
        internal string? Denied { get; init; }

        // A publishing budget is drawn only by the publishing action; the operation budget by every action.
        internal Exception? Exhausted { get; init; }

        public bool Allows(string action) => action != Denied;

        public void Demand(string action)
        {
            if (!Allows(action))
            {
                throw new CapabilityDeniedException(action);
            }

            if (Exhausted is OperationBudgetExceededException || (Exhausted is not null && action == "reviews.publish"))
            {
                throw Exhausted;
            }
        }
    }
}
