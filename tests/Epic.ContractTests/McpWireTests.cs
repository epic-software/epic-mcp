using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Database.Migrations;
using Epic.Designer.Data.Sql;
using Epic.Mcp;
using Epic.Modules.Designer;
using Epic.Reviews;
using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Findings;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests;

/// <summary>
/// Checks Reviews tool contracts over a connected in-process MCP client and host.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class McpWireTests
{
    private static Task<WireFixture> StartReviewsAsync(CancellationToken cancellationToken) =>
        WireFixture.StartAsync(new Epic.Modules.Reviews.ReviewsModule(), cancellationToken: cancellationToken);

    /// <summary>
    /// An incoherent evidence payload produces a classified rejection through the registered write tool.
    /// </summary>
    [Test, Property("Requirement", "BR-REVIEW-EVIDENCE")]
    [Arguments("""{"codeExcerpts":[{"reference":null,"text":"retry();"}]}""")]
    [Arguments("""{"citations":[null]}""")]
    [Arguments("""{"reproductionReport":{"plan":"Run the queue test.","executionRuns":[{"outcome":"Passed"}]}}""")]
    public async Task RegisterFinding_InvalidEvidence_ReportsValidationAndRejected(string evidence, CancellationToken cancellationToken)
    {
        await using WireFixture host = await StartReviewsAsync(cancellationToken);
        JsonObject request = JsonSerializer.SerializeToNode(Epic.Testing.CompositionCases.ValidArguments("reviews_finding_register")["request"], ModuleContract.Json)!.AsObject();
        request["operationKey"] = Guid.NewGuid().ToString("D");
        request["optionalEvidence"] = JsonNode.Parse(evidence);

        CallToolResult result = await host.Client.CallToolAsync("reviews_finding_register", new Dictionary<string, object?> { ["request"] = request }, cancellationToken: cancellationToken);

        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Meta?[ToolResults.FailureKey]?["code"]?.GetValue<string>()).IsEqualTo(ModuleErrorCodes.Validation);
        await Assert.That(ToolResults.WriteOutcomeOf(result)).IsEqualTo(WriteOutcome.Rejected);
    }

    [Test, Property("Requirement", "mcp-wire")]
    public async Task CallToolAsync_ProductionRegistration_ConstructsRequestAndProjectsResult(CancellationToken cancellationToken)
    {
        await using WireFixture host = await StartReviewsAsync(cancellationToken);
        // Arrange
        Dictionary<string, object?> arguments = Epic.Testing.CompositionCases.ValidArguments("reviews_finding_register");

        // Act
        CallToolResult result = await host.Client.CallToolAsync("reviews_finding_register", arguments, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(result.IsError == true).IsFalse();
        using var document = JsonDocument.Parse((await Assert.That(result.Content.OfType<TextContentBlock>()).HasSingleItem()).Text);
        await Assert.That(document.RootElement.GetProperty("title").GetString()).IsEqualTo("Title 31");
        await Assert.That(document.RootElement.GetProperty("description").GetString()).IsEqualTo("Description 43");

    }

    /// <summary>
    /// Pins independent Reviews tool names and an input schema before a provider is contacted.
    /// </summary>
    [Test, Property("Requirement", "mcp-wire")]
    public async Task ListToolsAsync_ReviewsRegistration_ExposesIndependentWireInventory(CancellationToken cancellationToken)
    {
        await using WireFixture host = await StartReviewsAsync(cancellationToken);
        // Arrange
        IList<McpClientTool> tools = await host.Client.ListToolsAsync(cancellationToken: cancellationToken);

        // Act
        IOrderedEnumerable<string> actual = tools.Select(tool => tool.Name).Order(StringComparer.Ordinal);

        // Assert
        await Assert.That(actual).IsEquivalentTo(new[] { "reviews_catalog", "reviews_finding_get", "reviews_finding_register", "reviews_findings_query", "reviews_flag_register", "reviews_list", "reviews_pull_request_detail", "reviews_pull_request_review", "reviews_pull_request_worktree" }, CollectionOrdering.Matching);
        using var input = JsonDocument.Parse(tools.Single(tool => tool.Name == "reviews_finding_register").JsonSchema.ToString());
        await Assert.That(input.RootElement.GetProperty("type").GetString()).IsEqualTo("object");
        await Assert.That(input.RootElement.GetProperty("required").EnumerateArray().Select(value => value.GetString())).Contains("request");
        await Assert.That(input.RootElement.GetProperty("properties").GetProperty("request").GetProperty("properties").GetProperty("title").GetProperty("type").GetString()).IsEqualTo("string");
    }


    [Test, Property("Requirement", "mcp-wire")]
    public async Task ReadResource_RecentFindings_ContainsTheRegisteredFinding(CancellationToken cancellationToken)
    {
        await using WireFixture host = await StartReviewsAsync(cancellationToken);
        // Arrange
        var request = new RegisterFindingRequest("wire-resource", "Resource read", "Read the recent findings.",
            "owner", "repo", "revision", 1, "High", "", FixtureIds.Repository);
        await host.Services.GetRequiredService<FindingService>().RegisterAsync(request, cancellationToken);

        // Act
        ReadResourceResult result = await host.Client.ReadResourceAsync("findings://recent", cancellationToken: cancellationToken);

        // Assert
        TextResourceContents resource = await Assert.That(result.Contents.OfType<TextResourceContents>()).HasSingleItem();
        await Assert.That(resource.MimeType).IsEqualTo("application/json");
        using var findings = JsonDocument.Parse(resource.Text);
        await Assert.That(findings.RootElement.EnumerateArray()).Contains(row => row.GetProperty("operationKey").GetString() == "wire-resource");
    }

    [Test, Property("Requirement", "finding-registration-wire")]
    public async Task CallToolAsync_FindingPullRequest_PreservesThePublicObservationFields(CancellationToken cancellationToken)
    {
        await using WireFixture host = await StartReviewsAsync(cancellationToken);
        // Arrange
        JsonObject pull = JsonNode.Parse("""
            {
              "targetRepository": { "provider": "ado", "organization": "https://dev.azure.com/example", "nativeRepositoryId": "target" },
              "number": 42,
              "externalReference": "review-42",
              "sourceRepository": { "provider": "ado", "organization": "https://dev.azure.com/example", "nativeRepositoryId": "fork" },
              "sourceRefName": "refs/heads/topic",
              "targetRefName": "refs/heads/main",
              "title": "Review",
              "status": "Completed",
              "isDraft": false,
              "createdBy": "Author",
              "createdAtUtc": "2026-01-01T00:00:00+00:00",
              "closedAtUtc": "2026-01-02T00:00:00+00:00",
              "webUrl": "https://example.test/review/42",
              "observedAtUtc": "2026-01-03T00:00:00+00:00",
              "reference": "ignored input"
            }
            """)!.AsObject();
        JsonObject request = JsonSerializer.SerializeToNode(Epic.Testing.CompositionCases.ValidArguments("reviews_finding_register")["request"],
            ModuleContract.Json)!.AsObject();
        request["operationKey"] = "wire-pr";
        request["revisionId"] = "wire-pr-revision";
        request["pullRequest"] = pull.DeepClone();

        // Act
        CallToolResult registered = await host.Client.CallToolAsync("reviews_finding_register", new Dictionary<string, object?> { ["request"] = request }, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(registered.IsError == true).IsFalse().Because(string.Join("", registered.Content.OfType<TextContentBlock>().Select(block => block.Text)));
        var id = JsonNode.Parse(((await Assert.That(registered.Content.Single()).IsTypeOf<TextContentBlock>())!).Text)!["id"]!.GetValue<string>();
        CallToolResult result = await host.Client.CallToolAsync("reviews_finding_get", new Dictionary<string, object?> { ["id"] = id }, cancellationToken: cancellationToken);
        await Assert.That(result.IsError == true).IsFalse();

        pull["reference"] = "number:42";
        JsonNode? actual = JsonNode.Parse(((await Assert.That(result.Content.Single()).IsTypeOf<TextContentBlock>())!).Text)!["detail"]!["pullRequest"];
        await Assert.That(JsonNode.DeepEquals(pull, actual)).IsTrue().Because($"Expected {pull}{Environment.NewLine}Actual {actual}");
    }

    [Test, Property("Requirement", "finding-registration-wire")]
    public async Task CallToolAsync_RegistrationRejectsLegacyAndConflictingRequests(CancellationToken cancellationToken)
    {
        await using WireFixture host = await StartReviewsAsync(cancellationToken);
        // Arrange
        var request = new Epic.Reviews.Contracts.Findings.RegisterFindingRequest("wire-conflict", "Conflict example", "Description 43",
            "owner-17", "repo-19", "wire-conflict-revision", 1, "High", "", FixtureIds.Repository);

        // Act
        CallToolResult legacy = await host.Client.CallToolAsync("reviews_finding_register", new Dictionary<string, object?>
        {
            ["request"] = new { operationKey = request.OperationKey, title = request.Title, description = request.ShortDescription }
        }, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(legacy.IsError).IsTrue();
        await Assert.That((legacy.Content.OfType<TextContentBlock>().Single()).Text).Contains("repository ID is required", StringComparison.Ordinal);

        CallToolResult valid = await host.Client.CallToolAsync("reviews_finding_register", new Dictionary<string, object?> { ["request"] = request }, cancellationToken: cancellationToken);
        await Assert.That(valid.IsError == true).IsFalse();
        CallToolResult conflict = await host.Client.CallToolAsync("reviews_finding_register", new Dictionary<string, object?>
        {
            ["request"] = request with { OwnerReference = "different-owner" }
        }, cancellationToken: cancellationToken);
        await Assert.That(conflict.IsError).IsTrue();
        // The client must learn why the write was rejected, not only that it failed.
        await Assert.That((conflict.Content.OfType<TextContentBlock>().Single()).Text).IsNotEqualTo("An error occurred invoking 'reviews_finding_register'.");
        CallToolResult query = await host.Client.CallToolAsync("reviews_findings_query", new Dictionary<string, object?> { ["text"] = "Conflict example" }, cancellationToken: cancellationToken);
        using var rows = JsonDocument.Parse((await Assert.That(query.Content.OfType<TextContentBlock>()).HasSingleItem()).Text);
        await Assert.That(rows.RootElement.GetProperty("findings").EnumerateArray()).HasSingleItem();
    }


    [Test, Property("Requirement", "pull-request-review-boundaries")]
    public async Task CallToolAsync_ReviewsAlone_RetainsAndReadsAReviewWithoutWorkspaceServices()
    {
        // Arrange
        var provider = new ReviewProvider();
        await using WireFixture fixture = await WireFixture.StartAsync(new Epic.Modules.Reviews.ReviewsModule(), provider, provider);
        var workspace = Guid.NewGuid();
        const string repository = "10000000-0000-0000-0000-000000000045";
        var organization = WorkspaceCatalogScope.OrganizationId.ToString("D");
        await using (EpicDbContext db = EpicDbContextFactory.Create(fixture.DatabasePath))
        {
            db.InsertWorkspace(workspace.ToString("D"), organization, "review", "Review");
            db.InsertRepository(repository, organization, workspace.ToString("D"), "Local");
            db.InsertCheckout(repository, workspace.ToString("D"), organization, "Repository", "REPOSITORY", "C:/repo");
            var connection = Guid.NewGuid().ToString("D");
            db.InsertProvider(connection, organization, "GitHub", "https://example.test");
            db.InsertRemote(repository, 0, organization, "https://example.test/repository",
                connection, "repository", JsonSerializer.Serialize(provider.Observation.TargetRepository));
        }

        // Act
        CallToolResult catalog = await fixture.Client.CallToolAsync("reviews_catalog", new Dictionary<string, object?> { ["workspaceId"] = workspace });

        // Assert
        await Assert.That(catalog.IsError == true).IsFalse().Because(string.Concat(catalog.Content.OfType<TextContentBlock>().Select(block => block.Text)));
        await Epic.Testing.WebPayload.MatchAsync("reviews_catalog", "seeded", catalog, CancellationToken.None);
        JsonElement providerRepository = await Assert.That(catalog.StructuredContent!.Value.GetProperty("repositories").EnumerateArray()).HasSingleItem();
        await Assert.That(providerRepository.GetProperty("repositoryId").GetString()).IsEqualTo(repository);
        await Assert.That((providerRepository.GetProperty("pullRequests").EnumerateArray().Single()).GetProperty("isLocal").GetBoolean()).IsFalse();
        var arguments = new Dictionary<string, object?>
        {
            ["workspaceId"] = workspace,
            ["repositoryId"] = repository,
            ["identity"] = provider.Observation.Identity
        };
        await Assert.That((await fixture.Client.CallToolAsync("reviews_pull_request_detail", arguments)).IsError).IsTrue();
        await Assert.That(provider.DetailReads).IsEqualTo(0);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            CallToolResult reviewed = await fixture.Client.CallToolAsync("reviews_pull_request_review", arguments);
            await Assert.That(reviewed.IsError == true).IsFalse();
            await Assert.That(reviewed.StructuredContent!.Value.GetProperty("isLocal").GetBoolean()).IsTrue();
            await Epic.Testing.WebPayload.MatchAsync("reviews_pull_request_review", "seeded", reviewed, CancellationToken.None);
        }
        CallToolResult listed = await fixture.Client.CallToolAsync("reviews_list", new Dictionary<string, object?> { ["workspaceId"] = workspace });
        await Epic.Testing.WebPayload.MatchAsync("reviews_list", "seeded", listed, CancellationToken.None);
        JsonElement reference = await Assert.That(listed.StructuredContent!.Value.GetProperty("reviews").EnumerateArray()).HasSingleItem();
        await Assert.That(reference.GetProperty("repositoryId").GetString()).IsEqualTo(repository);
        await Assert.That(reference.GetProperty("identity").GetProperty("reference").GetString()).IsEqualTo("external:reviews/42");
        CallToolResult detail = await fixture.Client.CallToolAsync("reviews_pull_request_detail", arguments);
        await Assert.That(detail.IsError == true).IsFalse();
        await Assert.That(detail.StructuredContent!.Value.GetProperty("details").GetProperty("commentCount").GetInt32()).IsEqualTo(2);
        await Epic.Testing.WebPayload.MatchAsync("reviews_pull_request_detail", "seeded", detail, CancellationToken.None);
        await using ReviewsDbContext retained = await fixture.Services.GetRequiredService<IDbContextFactory<ReviewsDbContext>>().CreateDbContextAsync();
        await Assert.That(await retained.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM PullRequests").SingleAsync()).IsEqualTo(1);
        await Assert.That(await retained.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM WorkspacePullRequestReviews").SingleAsync()).IsEqualTo(1);
    }

    /// <summary>
    /// Pins worktree payload and the requirement for both Reviews read and checkout authorization.
    /// </summary>
    [Test, Property("Requirement", "pull-request-review-boundaries")]
    [Arguments(null, true)]
    [Arguments("reviews.read", false)]
    [Arguments("workspace.checkout", false)]
    public async Task CallToolAsync_OpenReviewWorktree_DemandsBothActions(string? allowedActions, bool allowed, CancellationToken cancellationToken)
    {
        var provider = new WorktreeProvider();
        await using WireFixture fixture = await WireFixture.StartAsync(new Epic.Modules.Reviews.ReviewsModule(), origins: provider, configure: services =>
        {
            services.AddSingleton<ICapabilityAuthorization>(new Epic.Mcp.Host.CapabilityAuthorization(allowedActions));
            services.AddSingleton<IPullRequestHeadReader>(provider);
            services.AddSingleton<IWorkspaceWorktrees>(provider);
            services.AddSingleton<PullRequestWorktrees>();
        }, cancellationToken: cancellationToken);

        var arguments = new Dictionary<string, object?>
        {
            ["workspaceId"] = Epic.Testing.CatalogSeed.Workspace,
            ["repositoryId"] = Epic.Testing.CatalogSeed.Repository,
            ["identity"] = new PullRequestLocatorDto(new("github", "https://github.com/team", "17"), "number:42")
        };
        CallToolResult result = await fixture.Client.CallToolAsync("reviews_pull_request_worktree", arguments,
            cancellationToken: cancellationToken);

        await Assert.That(result.IsError == true).IsEqualTo(!allowed);
        await Assert.That(provider.ProviderReads).IsEqualTo(allowed ? 1 : 0);
        if (allowed)
        {
            await Epic.Testing.WebPayload.MatchAsync("reviews_pull_request_worktree", "seeded", result, cancellationToken);
        }
    }

    private sealed class WorktreeProvider : IGitOriginQueryService, IPullRequestHeadReader, IWorkspaceWorktrees
    {
        /// <summary>
        /// Counts provider access so the authorization test detects a rejected request that reached a provider.
        /// </summary>
        internal int ProviderReads { get; private set; }

        /// <summary>
        /// Supplies a test origin for the registered checkout.
        /// </summary>
        public Task<string> GetOriginAsync(string? checkoutPath, CancellationToken cancellationToken) =>
            Task.FromResult("https://github.com/team/repository.git");

        /// <summary>
        /// Supplies a pinned fetch target without performing any external request.
        /// </summary>
        public Task<WorkspaceReviewHead> ReadHeadAsync(string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken)
        {
            ProviderReads++;
            GitObjectId.TryParse(new string('a', 40), out GitObjectId? commit);
            return Task.FromResult(new WorkspaceReviewHead(42, origin, new Uri(origin), "refs/pull/42/head", commit!));
        }

        /// <summary>
        /// Returns a stable opaque worktree identifier for the golden payload.
        /// </summary>
        public Task<WorkspaceReviewWorktree> OpenReviewAsync(Guid workspaceId, Guid repositoryId, WorkspaceReviewHead head,
            CancellationToken cancellationToken) => Task.FromResult(new WorkspaceReviewWorktree("opaque-worktree"));
    }

    private sealed class ReviewProvider : IPullRequestQueryService, IGitOriginQueryService
    {
        internal PullRequestSnapshotDto Observation { get; } = new(new("test", "team", "native"), null, "reviews/42",
            null, "topic", "main", "Review", "open", false, null, null, null, null, DateTimeOffset.UnixEpoch);
        internal int DetailReads { get; private set; }
        public Task<string> GetOriginAsync(string? checkoutPath, CancellationToken token) => Task.FromResult("origin");
        public Task<IReadOnlyList<PullRequestPreviewDto>> ListActiveAsync(string origin, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<PullRequestPreviewDto>>([new(Observation, "Description")]);
        public Task<PullRequestPreviewDto> GetAsync(string origin, PullRequestLocatorDto identity, CancellationToken token) =>
            Task.FromResult(new PullRequestPreviewDto(Observation, "Description"));
        public Task<PullRequestDetailsDto> GetDetailsAsync(string origin, PullRequestLocatorDto identity, CancellationToken token)
        {
            DetailReads++;
            return Task.FromResult(new PullRequestDetailsDto(Observation, new PullRequestEvidenceDto("Author", "topic", "main", "Description", "Succeeded", [], [], [], [], 0, 0, 2, null)));
        }
    }

    /// <summary>
    /// Checks the structured validation classification returned over MCP for a blank finding title.
    /// </summary>
    [Test, Property("Requirement", "mcp-wire")]
    public async Task CallToolAsync_FindingWithEmptyTitle_ReturnsValidationError(CancellationToken cancellationToken)
    {
        await using WireFixture host = await StartReviewsAsync(cancellationToken);
        // Arrange
        Dictionary<string, object?> arguments = Epic.Testing.CompositionCases.ValidArguments("reviews_finding_register");
        JsonObject request = JsonSerializer.SerializeToNode(arguments["request"], ModuleContract.Json)!.AsObject();
        request["operationKey"] = "register-with-empty-title";
        request["revisionId"] = "empty-title-revision";
        request["title"] = "";
        arguments["request"] = request;

        // Act
        CallToolResult result = await host.Client.CallToolAsync("reviews_finding_register", arguments, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.Meta?[ToolResults.FailureKey]?["failure"]?.GetValue<string>()).IsEqualTo(nameof(ModuleFailure.Validation));
        await Assert.That(result.Content.OfType<TextContentBlock>().Single().Text).Contains("nonblank", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Runs production MCP tools over paired in-process streams and an isolated SQLite database.
/// </summary>
internal sealed class WireFixture : IAsyncDisposable
{
    private sealed class FixtureWorktreeEligibility : IWorkspaceWorktreeEligibility
    {
        public ReviewWorktreeCheckout Resolve(Guid workspaceId, Guid repositoryId, CancellationToken cancellationToken) =>
            new(ReviewWorktreeEligibility.Ready, Path.GetTempPath());
    }

    private readonly InMemoryMcpSession _session;
    private readonly TemporaryDirectory _storage;
    internal McpClient Client => _session.Client;
    internal IServiceProvider Services => _session.Services;
    internal string DatabasePath { get; }

    private WireFixture(InMemoryMcpSession session, TemporaryDirectory storage, string databasePath)
    {
        _session = session;
        _storage = storage;
        DatabasePath = databasePath;
    }

    /// <summary>
    /// Starts a host for the selected module and connects the client through its production tool registration.
    /// </summary>
    /// <remarks>Reviews uses local-only hosted verification. Supply <paramref name="source"/> or <paramref name="origins"/>
    /// to substitute the pull request or Git origin boundary for a case. The host applies the production tool boundary;
    /// supply <paramref name="capabilities"/> to connect as a client that declares them, such as MCP Apps support.</remarks>
    /// <returns>A started fixture whose host, client and database the caller owns through <see cref="DisposeAsync"/>.</returns>
    internal static async Task<WireFixture> StartAsync(IMcpModule module, IPullRequestQueryService? source = null, IGitOriginQueryService? origins = null,
        ClientCapabilities? capabilities = null, Action<IServiceCollection>? configure = null, CancellationToken cancellationToken = default)
    {
        var storage = new TemporaryDirectory();
        string path = Path.Combine(storage.Path, module.Id + ".db");
        bool reviews = module is Epic.Modules.Reviews.ReviewsModule;
        bool designer = module is DesignerModule;
        try
        {
            if (reviews || designer)
            {
                await Epic.Testing.TestDatabase.CreateAsync(path, cancellationToken);
            }

            if (reviews)
            {
                await Epic.Testing.CatalogSeed.EnsureRepositoryAsync(path, cancellationToken: cancellationToken);
            }

            InMemoryMcpSession session = await InMemoryMcpSession.StartAsync(Configure, cancellationToken, capabilities, InitializeAsync);
            return new(session, storage, path);
        }
        catch (Exception startupFailure)
        {
            try
            {
                storage.Dispose();
            }
            catch (Exception cleanupFailure)
            {
                throw new AggregateException(startupFailure, cleanupFailure);
            }

            throw;
        }

        void Configure(IServiceCollection services, IMcpServerBuilder mcp)
        {
            mcp.WithToolBoundary().WithAppResourceBoundary();
            services.AddSingleton<ICapabilityAuthorization>(new Epic.Mcp.Host.CapabilityAuthorization(null));
            if (reviews)
            {
                services.AddReviewsPersistence(path);
                services.AddWorkspacePersistence(path);
                services.AddSingleton<Epic.Reviews.Findings.FindingService>();
                services.AddSingleton<IFindingService>(provider => provider.GetRequiredService<FindingService>());
                services.AddSingleton<IWorkspaceHostedCommitVerifier>(LocalOnlyHostedCommitVerifier.Instance);
                services.AddSingleton<IFlagRegistrationService, FlagRegistrationService>();
                services.AddSingleton<Epic.Reviews.IRepositoryPullRequestService, Epic.Reviews.RepositoryPullRequests>();
                services.AddSingleton<Epic.Reviews.IPullRequestReviewService, Epic.Reviews.PullRequestReviews>();
                services.AddSingleton<IGitOriginQueryService>(origins ?? new Epic.Infra.Git.GitOriginQueryService());
                services.AddSingleton<IWorkspaceWorktreeEligibility, FixtureWorktreeEligibility>();
                services.AddSingleton<IPullRequestQueryService>(source ?? new Epic.Modules.Reviews.RoutingPullRequestServices([]));
            }
            else if (designer)
            {
                services.AddWorkspacePersistence(path, WorkspaceAccess.Unrestricted);
                DesignerModule.ConfigureServices(services, path);
            }
            else
            {
                module.ConfigureServices(services);
            }

            configure?.Invoke(services);
            module.ConfigureMcp(mcp);
        }

        Task InitializeAsync(IServiceProvider services, CancellationToken token) => module switch
        {
            Epic.Modules.Reviews.ReviewsModule => ReviewsPersistence.VerifySchemaAsync(path, token).AsTask(),
            DesignerModule => DesignerPersistence.VerifySchemaAsync(path, null, token).AsTask(),
            _ => module.InitializeAsync(services, token).AsTask()
        };
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync() => FixtureCleanup.RunAsync(_session.DisposeAsync, () =>
    {
        _storage.Dispose();
        return ValueTask.CompletedTask;
    });
}
