using System.Text.Json;
using Epic.Mcp;
using Epic.Modules.Reviews;
using Epic.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Contracts.Findings;
using Epic.Testing;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Epic.UnitTests;

/// <summary>
/// Every Reviews tool reports the same business failures in the same words, and nothing else.
/// </summary>
[Trait("Boundary", "Unit")]
[Trait("Requirement", "reviews-tool-failures")]
public sealed class ReviewsToolFailureTests
{
    private const string FlagMessage = "Flag registration outcome is uncertain. Retry with the same Flag ID.";
    private static readonly Guid Workspace = new("10000000-0000-0000-0000-0000000000bb");

    public static TheoryData<Exception, ModuleFailure, string> BusinessFailures => new()
    {
        { new ReviewValidationException("Choose a repository registered in the selected workspace."), ModuleFailure.Validation, "Choose a repository registered in the selected workspace." },
        { new ReviewNotFoundException("The Finding is unavailable in this workspace."), ModuleFailure.NotFound, "The Finding is unavailable in this workspace." },
        { new FlagNotFoundException("flag-1"), ModuleFailure.NotFound, "Flag 'flag-1' does not exist in the selected workspace." },
        { new ReviewConflictException("This Flag ID already belongs to a different registration."), ModuleFailure.Conflict, "This Flag ID already belongs to a different registration." },
        { new FlagDecisionConflictException("flag-1"), ModuleFailure.Conflict, "Flag 'flag-1' already has a different decision." },
        { new ReviewStorageException(ReviewStorageFailure.Unavailable, "The review store is unavailable or contains invalid data.", new IOException("disk")), ModuleFailure.Unavailable, "MOD101: The review store is unavailable or contains invalid data." },
        { new ReviewStorageException(ReviewStorageFailure.OutcomeUnknown, FlagMessage, new IOException("disk")), ModuleFailure.OutcomeUnknown, "MOD102: " + FlagMessage }
    };

    [Fact]
    public async Task FlagsRegister_UncertainCommit_TellsTheCallerToRetryWithTheFlagIdentity()
    {
        var failure = new ReviewStorageException(ReviewStorageFailure.OutcomeUnknown, FlagMessage, new IOException("disk"));

        ModuleOperationException error = await Assert.ThrowsAsync<ModuleOperationException>(() => RegisterFlagAsync(failure));

        Assert.Equal(ModuleFailure.OutcomeUnknown, error.Failure);
        Assert.Equal("MOD102: " + FlagMessage, error.Message);
        Assert.DoesNotContain("operation key", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Same(failure, error.InnerException);
    }

    [Theory]
    [MemberData(nameof(BusinessFailures))]
    public async Task TypedTool_BusinessFailure_IsClassifiedWithItsOwnMessage(Exception failure, ModuleFailure expected, string message)
    {
        ModuleOperationException error = await Assert.ThrowsAsync<ModuleOperationException>(() => RegisterFlagAsync(failure));

        Assert.Equal(expected, error.Failure);
        Assert.Equal(message, error.Message);
    }

    [Theory]
    [MemberData(nameof(BusinessFailures))]
    public async Task ResultTool_BusinessFailure_ReturnsTheSameMessageAsATypedTool(Exception failure, ModuleFailure expected, string message)
    {
        CallToolResult result = await DecideFlagAsync(failure, new Authorization());

        Assert.True(result.IsError);
        Assert.Equal(message, Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
        Assert.Equal(expected == ModuleFailure.OutcomeUnknown ? "Unknown" : "Rejected",
            result.StructuredContent!.Value.GetProperty("writeOutcome").GetString());
    }

    [Fact]
    public async Task TypedTool_ProgrammingError_IsNotReportedAsInvalidInput()
    {
        var bug = new ArgumentNullException("source", "internal detail");

        ArgumentNullException error = await Assert.ThrowsAsync<ArgumentNullException>(() => RegisterFlagAsync(bug));

        Assert.Same(bug, error);
    }

    [Fact]
    public async Task ResultTool_ProgrammingError_IsNotReportedAsInvalidInput()
    {
        var bug = new ArgumentException("internal detail");

        ArgumentException error = await Assert.ThrowsAsync<ArgumentException>(() => DecideFlagAsync(bug, new Authorization()));

        Assert.Same(bug, error);
    }

    [Fact]
    public async Task ResultTool_Cancellation_Propagates()
    {
        await Assert.ThrowsAsync<OperationCanceledException>(() => DecideFlagAsync(new OperationCanceledException(), new Authorization()));
    }

    [Fact]
    public async Task DeniedCapability_IsReportedInTheSameWordsByBothKindsOfTool()
    {
        var denied = new Authorization { Denied = "reviews.register" };

        McpException typed = await Assert.ThrowsAsync<McpException>(() => RegisterFlagAsync(new InvalidOperationException("must not run"), denied));
        CallToolResult result = await DecideFlagAsync(new InvalidOperationException("must not run"), denied);

        Assert.Equal("Reviews access is not authorized.", typed.Message);
        Assert.True(result.IsError);
        Assert.Equal(typed.Message, Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
        Assert.Equal("Rejected", result.StructuredContent!.Value.GetProperty("writeOutcome").GetString());
    }

    [Fact]
    public async Task DecideFlag_RecordsTheActorTheHostSupplies()
    {
        var decisions = new Decisions(null);

        CallToolResult result = await DecideFlagAsync(decisions, new Authorization());

        Assert.NotEqual(true, result.IsError);
        Assert.Equal("Test reviewer", decisions.Command!.DecidedBy);
        Assert.Equal(Workspace, decisions.Command.WorkspaceId);
        Assert.Equal(FlagVerdict.Dismissed, decisions.Command.Verdict);
        Assert.Equal("reviewed-revision", decisions.Command.ExpectedRevisionId);
    }

    [Theory]
    [InlineData("reviews.read", "[]", "Action input must be a JSON object.")]
    [InlineData("reviews.read", "{}", "Action input requires the text property 'id'.")]
    [InlineData("reviews.read", """{"id":null}""", "Action input requires the text property 'id'.")]
    [InlineData("reviews.read", """{"id":7}""", "Action input property 'id' must be text.")]
    [InlineData("reviews.query", """{"text":7}""", "Action input property 'text' must be text.")]
    [InlineData("reviews.register", "null", "Action input requires a Finding registration.")]
    [InlineData("reviews.register", """{"operationKey":7}""", "Action input is not a valid Finding registration.")]
    public async Task HttpAction_MalformedInput_IsReportedAsValidationWithoutReachingTheUseCase(string action, string json, string message)
    {
        var findings = new Findings();
        using ServiceProvider services = ActionServices(findings);
        using var input = JsonDocument.Parse(json);

        ModuleOperationException error = await Assert.ThrowsAsync<ModuleOperationException>(() =>
            Actions(services).InvokeAsync(action, input.RootElement, TestContext.Current.CancellationToken).AsTask());

        Assert.Equal(ModuleFailure.Validation, error.Failure);
        Assert.Equal(message, error.Message);
        Assert.Empty(findings.Calls);
    }

    [Theory]
    [InlineData("{}", null)]
    [InlineData("""{"text":null}""", null)]
    [InlineData("""{"text":"queue"}""", "queue")]
    public async Task HttpAction_Query_PassesAnOptionalTextToTheUseCase(string json, string? expected)
    {
        var findings = new Findings();
        using ServiceProvider services = ActionServices(findings);
        using var input = JsonDocument.Parse(json);

        await Actions(services).InvokeAsync("reviews.query", input.RootElement, TestContext.Current.CancellationToken);

        Assert.Equal(new[] { expected }, findings.Calls);
    }

    private static ServiceProvider ActionServices(Findings findings)
    {
        var services = new ServiceCollection();
        new ReviewsModule().ConfigureServices(services);
        // The last registration wins, so the action handler receives the recording use case.
        services.AddSingleton<IFindingService>(findings);
        services.AddSingleton<ICapabilityAuthorization>(new Authorization());
        return services.BuildServiceProvider();
    }

    private static IModuleActions Actions(ServiceProvider services) =>
        Assert.Single(services.GetServices<IModuleActions>(), actions => actions.ModuleId == ReviewsModule.ModuleId);

    private static Task<CallToolResult> RegisterFlagAsync(Exception failure, Authorization? authorization = null)
    {
        var request = new RegisterFlag("flag-1", Workspace, Guid.NewGuid(), "Title", "Description", "Raiser", "4f8a2c17cfc14e1dad44cf103ebc2edc19c74207", new EvidencePayload(new("Author")), Branch: "main");
        return RegisteredTools.InvokeAsync(new ReviewsModule(), services =>
        {
            services.AddSingleton<IFlagRegistrationService>(new Flags(failure));
            services.AddSingleton<ICapabilityAuthorization>(authorization ?? new Authorization());
        }, "flags_register", new { request }, TestContext.Current.CancellationToken);
    }

    private static Task<CallToolResult> DecideFlagAsync(Exception failure, Authorization authorization) =>
        DecideFlagAsync(new Decisions(failure), authorization);

    private static Task<CallToolResult> DecideFlagAsync(Decisions decisions, Authorization authorization)
    {
        var module = new ReviewsModule();
        module.AttachToApp("ui://test/workspace");
        return RegisteredTools.InvokeAsync(module, services =>
        {
            services.AddSingleton<IFlagDecisionService>(decisions);
            services.AddSingleton<IReviewQueryService>(new Unused());
            services.AddSingleton<IFindingCommentService>(new Unused());
            services.AddSingleton<IFindingIssueService>(new Unused());
            services.AddSingleton<IDecisionActor>(new Actor());
            services.AddSingleton<ICapabilityAuthorization>(authorization);
        }, "workspace_flag_decide", new { workspaceId = Workspace, flagId = "flag-1", expectedRevisionId = "reviewed-revision", verdict = "Dismissed" }, TestContext.Current.CancellationToken);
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

        public ValueTask<FindingResponse?> GetAsync(string id, CancellationToken cancellationToken)
        {
            Calls.Add(id);
            return ValueTask.FromResult<FindingResponse?>(null);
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

    private sealed class Unused : IReviewQueryService, IFindingCommentService, IFindingIssueService
    {
        public Task<FindingIssueTarget> GetTargetAsync(Guid workspaceId, string findingId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FindingIssueReceipt> OpenAsync(OpenFindingIssue command, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<ReviewSnapshot> ReadAsync(ReviewQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FindingDetail?> FindFindingAsync(Guid workspaceId, string findingId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FlagDetail?> FindFlagAsync(Guid workspaceId, string flagId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FindingCommentReceipt> PostAsync(PostFindingComment command, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class Actor : IDecisionActor
    {
        public string Name => "Test reviewer";
    }

    private sealed class Authorization : ICapabilityAuthorization
    {
        internal string? Denied { get; init; }

        public bool Allows(string action) => action != Denied;

        public void Demand(string action)
        {
            if (!Allows(action))
            {
                throw new CapabilityDeniedException(action);
            }
        }
    }
}
