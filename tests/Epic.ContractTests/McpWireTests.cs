using System.IO.Pipelines;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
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
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Epic.ContractTests;

[Trait("Boundary", "Contract")]
public sealed class McpWireTests
{
    [Fact, Trait("Requirement", "mcp-wire")]
    public async Task CallToolAsync_ProductionRegistration_ConstructsRequestAndProjectsResult()
    {
        await using WireFixture fixture = await WireFixture.StartAsync(new Epic.Modules.Reviews.ReviewsModule());
        Dictionary<string, object?> arguments = Epic.Testing.CompositionCases.ValidArguments("findings_register");
        CallToolResult result = await fixture.Client.CallToolAsync("findings_register", arguments);

        Assert.False(result.IsError == true);
        using var document = JsonDocument.Parse(Assert.Single(result.Content.OfType<TextContentBlock>()).Text);
        Assert.Equal("Title 31", document.RootElement.GetProperty("title").GetString());
        Assert.Equal("Description 43", document.RootElement.GetProperty("description").GetString());
        using var sent = JsonDocument.Parse(fixture.ClientWrites.Lines.Single(line => line.Contains("\"tools/call\"", StringComparison.Ordinal)));
        Assert.Equal("2.0", sent.RootElement.GetProperty("jsonrpc").GetString());
        Assert.Equal("findings_register", sent.RootElement.GetProperty("params").GetProperty("name").GetString());
        Assert.Equal("Description 43", sent.RootElement.GetProperty("params").GetProperty("arguments").GetProperty("request").GetProperty("shortDescription").GetString());
        Assert.Equal(JsonValueKind.Number, sent.RootElement.GetProperty("id").ValueKind);
    }

    [Fact, Trait("Requirement", "mcp-wire")]
    public async Task ListToolsAsync_ReviewsRegistration_ExposesIndependentWireInventory()
    {
        await using WireFixture fixture = await WireFixture.StartAsync(new Epic.Modules.Reviews.ReviewsModule());
        IList<McpClientTool> tools = await fixture.Client.ListToolsAsync();

        Assert.Equal(new[] { "findings_get", "findings_query", "findings_register", "flags_register", "reviews_catalog", "reviews_list", "reviews_pull_request_detail", "reviews_pull_request_review" },
            tools.Select(tool => tool.Name).Order(StringComparer.Ordinal));
        using var input = JsonDocument.Parse(tools.Single(tool => tool.Name == "findings_register").JsonSchema.ToString());
        Assert.Equal("object", input.RootElement.GetProperty("type").GetString());
        Assert.Contains("request", input.RootElement.GetProperty("required").EnumerateArray().Select(value => value.GetString()));
        Assert.Equal("string", input.RootElement.GetProperty("properties").GetProperty("request").GetProperty("properties").GetProperty("title").GetProperty("type").GetString());
    }


    [Theory, Trait("Requirement", "mcp-wire")]
    [InlineData("findings_get")]
    [InlineData("findings_query")]
    public async Task CallToolAsync_ReadPrimitive_ProjectsArrangedApplicationState(string tool)
    {
        IMcpModule module = new Epic.Modules.Reviews.ReviewsModule();
        await using WireFixture fixture = await WireFixture.StartAsync(module);
        var arguments = new Dictionary<string, object?>();
        string expected;
        switch (tool)
        {
            case "findings_get":
            case "findings_query":
                FindingResponse finding = await fixture.Services.GetRequiredService<Epic.Reviews.Findings.FindingService>()
                    .RegisterAsync(new("operation-29", "Title 31", "Description 43", "owner-17", "repo-19", "revision-23", 1, "High", "", FixtureIds.Repository), CancellationToken.None);
                arguments[tool == "findings_get" ? "id" : "text"] = tool == "findings_get" ? finding.Id : "Title 31";
                expected = JsonSerializer.Serialize(new { id = finding.Id, operationKey = "operation-29", title = "Title 31", description = "Description 43", registeredAt = finding.RegisteredAt }, ModuleContract.Json);
                if (tool == "findings_query")
                {
                    expected = "[" + expected + "]";
                }
                else
                {
                    JsonObject projection = System.Text.Json.Nodes.JsonNode.Parse(expected)!.AsObject();
                    FindingResponse? detail = await fixture.Services.GetRequiredService<Epic.Reviews.Findings.FindingService>()
                        .GetAsync(finding.Id, CancellationToken.None);
                    var options = new JsonSerializerOptions(ModuleContract.Json)
                    {
                        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
                    };
                    projection["detail"] = JsonSerializer.SerializeToNode(detail!.Detail, options);
                    expected = projection.ToJsonString();
                }
                break;
            default: throw new ArgumentOutOfRangeException(nameof(tool));
        }

        CallToolResult result = await fixture.Client.CallToolAsync(tool, arguments);

        Assert.False(result.IsError == true);
        var actual = Assert.Single(result.Content.OfType<TextContentBlock>()).Text;
        Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(System.Text.Json.Nodes.JsonNode.Parse(expected),
            System.Text.Json.Nodes.JsonNode.Parse(actual)), $"Expected {expected}{Environment.NewLine}Actual {actual}");
    }

    [Theory, Trait("Requirement", "mcp-wire")]
    [InlineData("reviews", "findings://recent", "[]")]
    public async Task ReadResourceAsync_ProductionRegistration_ReturnsExactEmptyProjection(string id, string uri, string expected)
    {
        IMcpModule module = id switch
        {
            "reviews" => new Epic.Modules.Reviews.ReviewsModule(),
            _ => throw new ArgumentOutOfRangeException(nameof(id))
        };
        await using WireFixture fixture = await WireFixture.StartAsync(module);

        ReadResourceResult result = await fixture.Client.ReadResourceAsync(uri);

        TextResourceContents resource = Assert.IsType<TextResourceContents>(Assert.Single(result.Contents));
        Assert.Equal(uri, resource.Uri);
        Assert.Equal("application/json", resource.MimeType);
        Assert.Equal(expected, resource.Text);
    }


    [Fact, Trait("Requirement", "finding-registration-wire")]
    public async Task CallToolAsync_FindingPullRequest_PreservesThePublicObservationFields()
    {
        await using WireFixture fixture = await WireFixture.StartAsync(new Epic.Modules.Reviews.ReviewsModule());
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
        JsonObject request = JsonSerializer.SerializeToNode(Epic.Testing.CompositionCases.ValidArguments("findings_register")["request"],
            ModuleContract.Json)!.AsObject();
        request["pullRequest"] = pull.DeepClone();

        CallToolResult registered = await fixture.Client.CallToolAsync("findings_register", new Dictionary<string, object?> { ["request"] = request });
        Assert.False(registered.IsError == true, string.Join("", registered.Content.OfType<TextContentBlock>().Select(block => block.Text)));
        var id = JsonNode.Parse(Assert.IsType<TextContentBlock>(Assert.Single(registered.Content)).Text)!["id"]!.GetValue<string>();
        CallToolResult result = await fixture.Client.CallToolAsync("findings_get", new Dictionary<string, object?> { ["id"] = id });
        Assert.False(result.IsError == true);

        pull["reference"] = "number:42";
        JsonNode? actual = JsonNode.Parse(Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text)!["detail"]!["pullRequest"];
        Assert.True(JsonNode.DeepEquals(pull, actual), $"Expected {pull}{Environment.NewLine}Actual {actual}");
    }

    [Fact, Trait("Requirement", "finding-registration-wire")]
    public async Task CallToolAsync_RegistrationRejectsLegacyAndConflictingRequests()
    {
        await using WireFixture fixture = await WireFixture.StartAsync(new Epic.Modules.Reviews.ReviewsModule());
        var request = new Epic.Reviews.Contracts.Findings.RegisterFindingRequest("operation-29", "Title 31", "Description 43",
            "owner-17", "repo-19", "revision-23", 1, "High", "", FixtureIds.Repository);
        CallToolResult legacy = await fixture.Client.CallToolAsync("findings_register", new Dictionary<string, object?>
        {
            ["request"] = new { operationKey = request.OperationKey, title = request.Title, description = request.ShortDescription }
        });
        Assert.True(legacy.IsError);
        Assert.Contains("repository ID is required", Assert.Single(legacy.Content.OfType<TextContentBlock>()).Text, StringComparison.Ordinal);

        CallToolResult valid = await fixture.Client.CallToolAsync("findings_register", new Dictionary<string, object?> { ["request"] = request });
        Assert.False(valid.IsError == true);
        CallToolResult conflict = await fixture.Client.CallToolAsync("findings_register", new Dictionary<string, object?>
        {
            ["request"] = request with { OwnerReference = "different-owner" }
        });
        Assert.True(conflict.IsError);
        // The client must learn why the write was rejected, not only that it failed.
        Assert.NotEqual("An error occurred invoking 'findings_register'.", Assert.Single(conflict.Content.OfType<TextContentBlock>()).Text);
        CallToolResult query = await fixture.Client.CallToolAsync("findings_query");
        using var rows = JsonDocument.Parse(Assert.Single(query.Content.OfType<TextContentBlock>()).Text);
        Assert.Single(rows.RootElement.EnumerateArray());
    }


    [Fact, Trait("Requirement", "pull-request-review-boundaries")]
    public async Task CallToolAsync_ReviewsAlone_RetainsAndReadsAReviewWithoutWorkspaceServices()
    {
        var provider = new ReviewProvider();
        await using WireFixture fixture = await WireFixture.StartAsync(new Epic.Modules.Reviews.ReviewsModule(), provider, provider);
        var workspace = Guid.NewGuid();
        var repository = Guid.NewGuid().ToString("D");
        var organization = WorkspaceCatalogScope.OrganizationId.ToString("D");
        await using (EpicDbContext db = EpicDbContextFactory.Create(fixture.DatabasePath))
        {
            db.InsertWorkspace(workspace.ToString("D"), organization, "review", "Review");
            db.InsertRepository(repository, organization, "Local");
            db.InsertCheckout(repository, workspace.ToString("D"), organization, "Repository", "REPOSITORY", "C:/repo");
            var connection = Guid.NewGuid().ToString("D");
            db.InsertProvider(connection, organization, "GitHub", "https://example.test");
            db.InsertRemote(repository, 0, organization, "https://example.test/repository",
                connection, "repository", JsonSerializer.Serialize(provider.Observation.TargetRepository));
        }
        CallToolResult catalog = await fixture.Client.CallToolAsync("reviews_catalog", new Dictionary<string, object?> { ["workspaceId"] = workspace });
        Assert.False(catalog.IsError == true, string.Concat(catalog.Content.OfType<TextContentBlock>().Select(block => block.Text)));
        JsonElement providerRepository = Assert.Single(catalog.StructuredContent!.Value.GetProperty("repositories").EnumerateArray());
        Assert.Equal(repository, providerRepository.GetProperty("repositoryId").GetString());
        Assert.False(Assert.Single(providerRepository.GetProperty("pullRequests").EnumerateArray()).GetProperty("isLocal").GetBoolean());
        var arguments = new Dictionary<string, object?>
        {
            ["workspaceId"] = workspace,
            ["repositoryId"] = repository,
            ["identity"] = provider.Observation.Identity
        };
        Assert.True((await fixture.Client.CallToolAsync("reviews_pull_request_detail", arguments)).IsError);
        Assert.Equal(0, provider.DetailReads);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            CallToolResult reviewed = await fixture.Client.CallToolAsync("reviews_pull_request_review", arguments);
            Assert.False(reviewed.IsError == true);
            Assert.True(reviewed.StructuredContent!.Value.GetProperty("isLocal").GetBoolean());
        }
        CallToolResult listed = await fixture.Client.CallToolAsync("reviews_list", new Dictionary<string, object?> { ["workspaceId"] = workspace });
        JsonElement reference = Assert.Single(listed.StructuredContent!.Value.GetProperty("reviews").EnumerateArray());
        Assert.Equal(repository, reference.GetProperty("repositoryId").GetString());
        Assert.Equal("external:reviews/42", reference.GetProperty("identity").GetProperty("reference").GetString());
        CallToolResult detail = await fixture.Client.CallToolAsync("reviews_pull_request_detail", arguments);
        Assert.False(detail.IsError == true);
        Assert.Equal(2, detail.StructuredContent!.Value.GetProperty("details").GetProperty("commentCount").GetInt32());
        await using ReviewsDbContext retained = await fixture.Services.GetRequiredService<IDbContextFactory<ReviewsDbContext>>().CreateDbContextAsync();
        Assert.Equal(1, await retained.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM PullRequests").SingleAsync());
        Assert.Equal(1, await retained.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM WorkspacePullRequestReviews").SingleAsync());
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

    [Fact, Trait("Requirement", "mcp-wire")]
    public async Task CallToolAsync_DeliberatelyInvalidFinding_ReturnsToolFailure()
    {
        await using WireFixture fixture = await WireFixture.StartAsync(new Epic.Modules.Reviews.ReviewsModule());
        Dictionary<string, object?> arguments = Epic.Testing.CompositionCases.ValidArguments("findings_register");
        JsonObject request = JsonSerializer.SerializeToNode(arguments["request"], ModuleContract.Json)!.AsObject();
        request["title"] = "";
        arguments["request"] = request;
        CallToolResult result = await fixture.Client.CallToolAsync("findings_register", arguments);

        Assert.True(result.IsError);
        Assert.NotEmpty(Assert.Single(result.Content.OfType<TextContentBlock>()).Text);
    }
}

/// <summary>
/// Runs production MCP tools over paired in-process streams and an isolated SQLite database.
/// </summary>
internal sealed class WireFixture : IAsyncDisposable
{
    private readonly IHost _host;
    private readonly TemporaryDirectory _storage;
    internal McpClient Client { get; private set; } = null!;
    internal RecordingStream ClientWrites { get; }
    internal IServiceProvider Services => _host.Services;
    private WireFixture(IHost host, RecordingStream writes, TemporaryDirectory storage, string databasePath)
    {
        this._host = host;
        this._storage = storage;
        ClientWrites = writes;
        DatabasePath = databasePath;
    }

    internal string DatabasePath { get; }

    /// <summary>
    /// Starts a host for the selected module and connects the client through its production tool registration.
    /// </summary>
    /// <remarks>Reviews uses local-only hosted verification. Supply <paramref name="source"/> or <paramref name="origins"/>
    /// to substitute the pull request or Git origin boundary for a case.</remarks>
    /// <returns>A started fixture whose host, client and database the caller owns through <see cref="DisposeAsync"/>.</returns>
    internal static async Task<WireFixture> StartAsync(IMcpModule module, IPullRequestQueryService? source = null, IGitOriginQueryService? origins = null)
    {
        var input = new Pipe();
        var output = new Pipe();
        var writes = new RecordingStream(input.Writer.AsStream());
        HostApplicationBuilder builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<ICapabilityAuthorization>(new Epic.Mcp.Host.CapabilityAuthorization(null));
        IMcpServerBuilder mcp = builder.Services.AddMcpServer().WithStreamServerTransport(input.Reader.AsStream(), output.Writer.AsStream());
        var storage = new TemporaryDirectory();
        string path = Path.Combine(storage.Path, module.Id + ".db");
        if (module is Epic.Modules.Reviews.ReviewsModule)
        {
            await Epic.Database.Migrations.EpicDatabaseMigrator.ApplyAsync(path);
            await Epic.Testing.CatalogSeed.EnsureRepositoryAsync(path);
            builder.Services.AddReviewsPersistence(path);
            builder.Services.AddWorkspacePersistence(path);
            builder.Services.AddSingleton<Epic.Reviews.Findings.FindingService>();
            builder.Services.AddSingleton<IFindingService>(provider => provider.GetRequiredService<FindingService>());
            builder.Services.AddSingleton<IWorkspaceHostedCommitVerifier>(LocalOnlyHostedCommitVerifier.Instance);
            builder.Services.AddSingleton<IFlagRegistrationService, FlagRegistrationService>();
            builder.Services.AddSingleton<Epic.Reviews.IRepositoryPullRequestService, Epic.Reviews.RepositoryPullRequests>();
            builder.Services.AddSingleton<Epic.Reviews.IPullRequestReviewService, Epic.Reviews.PullRequestReviews>();
            builder.Services.AddSingleton<IGitOriginQueryService>(origins ?? new Epic.Infra.Git.GitOriginQueryService());
            builder.Services.AddSingleton<IPullRequestQueryService>(source ?? new Epic.Modules.Reviews.RoutingPullRequestServices([]));
        }
        else if (module is DesignerModule)
        {
            await EpicDatabaseMigrator.ApplyAsync(path);
            builder.Services.AddWorkspacePersistence(path, WorkspaceAccess.Unrestricted);
            DesignerModule.ConfigureServices(builder.Services, path);
        }
        else
        {
            module.ConfigureServices(builder.Services);
        }

        module.ConfigureMcp(mcp);
        IHost host = builder.Build();
        var fixture = new WireFixture(host, writes, storage, path);
        if (module is Epic.Modules.Reviews.ReviewsModule)
        {
            await ReviewsPersistence.VerifySchemaAsync(fixture.DatabasePath, CancellationToken.None);
        }
        else if (module is DesignerModule)
        {
            await DesignerPersistence.VerifySchemaAsync(path, null, CancellationToken.None);
        }
        else
        {
            await module.InitializeAsync(host.Services, CancellationToken.None);
        }

        await host.StartAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        fixture.Client = await McpClient.CreateAsync(new StreamTransport(writes, output.Reader.AsStream()),
            cancellationToken: timeout.Token);
        return fixture;
    }

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        await _host.StopAsync();
        _host.Dispose();
        _storage.Dispose();
    }

    private sealed class StreamTransport(Stream input, Stream output) : IClientTransport
    {
        public string Name => "controlled-pipes";
        public Task<ITransport> ConnectAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<ITransport>(new JsonStreamSession(input, output));
        }
    }
}

internal sealed class RecordingStream(Stream inner) : Stream
{
    private readonly MemoryStream _recorded = new();
    internal string[] Lines => Encoding.UTF8.GetString(_recorded.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries);
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() => inner.Flush();
    public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
    public override void Write(byte[] buffer, int offset, int count) { _recorded.Write(buffer, offset, count); inner.Write(buffer, offset, count); }
    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        _recorded.Write(buffer.Span);
        await inner.WriteAsync(buffer, cancellationToken);
    }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    protected override void Dispose(bool disposing) { if (disposing) { _recorded.Dispose(); inner.Dispose(); } base.Dispose(disposing); }
}

/// <summary>
/// Frames SDK messages as JSON lines and projects incoming frames without using SDK serialization helpers.
/// </summary>
internal sealed class JsonStreamSession : ITransport
{
    private readonly Stream _input;
    private readonly StreamReader _reader;
    private readonly CancellationTokenSource _stopping = new();
    private readonly Channel<JsonRpcMessage> _messages = Channel.CreateUnbounded<JsonRpcMessage>();
    private readonly Task _pump;
    public string? SessionId => null;
    public ChannelReader<JsonRpcMessage> MessageReader => _messages.Reader;

    internal JsonStreamSession(Stream input, Stream output)
    {
        this._input = input;
        _reader = new(output, new UTF8Encoding(false));
        _pump = ReadAsync();
    }

    public async Task SendMessageAsync(JsonRpcMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message, message.GetType(), ModuleContract.Json) + "\n");
        await _input.WriteAsync(bytes, cancellationToken);
        await _input.FlushAsync(cancellationToken);
    }

    private async Task ReadAsync()
    {
        try
        {
            while (await _reader.ReadLineAsync(_stopping.Token) is { } line)
            {
                using var document = JsonDocument.Parse(line);
                JsonElement root = document.RootElement;
                Type type = root.TryGetProperty("method", out _) ?
                    (root.TryGetProperty("id", out _) ? typeof(JsonRpcRequest) : typeof(JsonRpcNotification)) :
                    (root.TryGetProperty("error", out _) ? typeof(JsonRpcError) : typeof(JsonRpcResponse));
                JsonRpcMessage message = (JsonRpcMessage?)JsonSerializer.Deserialize(line, type, ModuleContract.Json)
                    ?? throw new JsonException("Null server frame.");
                await _messages.Writer.WriteAsync(message, _stopping.Token);
            }
            _messages.Writer.TryComplete();
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested) { _messages.Writer.TryComplete(); }
        catch (Exception error) { _messages.Writer.TryComplete(error); }
    }

    public async ValueTask DisposeAsync()
    {
        await _stopping.CancelAsync();
        await _pump;
        _reader.Dispose();
        await _input.DisposeAsync();
        _stopping.Dispose();
    }
}
