using Epic.Configuration;
using Epic.Providers.Contracts.Git;
using Epic.Providers.Contracts.PullRequests;
using System.IO.Pipelines;
using System.Text;
using System.Threading.Channels;
using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Mcp;
using Epic.Infra.Sql;
using Epic.Infra.Sql.Findings;
using Microsoft.EntityFrameworkCore;
using Epic.PromptAssistance;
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
        await using var fixture = await WireFixture.StartAsync(new PromptAssistanceModule());
        var request = new PromptEvaluationRequest("Please verify this defined behavior and return the requested output.");

        var result = await fixture.Client.CallToolAsync("prompt_evaluate", new Dictionary<string, object?> { ["request"] = request });

        Assert.False(result.IsError == true);
        var content = Assert.Single(result.Content.OfType<TextContentBlock>());
        using var document = JsonDocument.Parse(content.Text);
        Assert.Equal(1, document.RootElement.GetProperty("score").GetDouble());
        Assert.Empty(document.RootElement.GetProperty("diagnostics").EnumerateArray());
        using var sent = JsonDocument.Parse(fixture.ClientWrites.Lines.Single(line => line.Contains("\"tools/call\"", StringComparison.Ordinal)));
        Assert.Equal("2.0", sent.RootElement.GetProperty("jsonrpc").GetString());
        Assert.Equal("prompt_evaluate", sent.RootElement.GetProperty("params").GetProperty("name").GetString());
        Assert.Equal(request.Prompt, sent.RootElement.GetProperty("params").GetProperty("arguments").GetProperty("request").GetProperty("prompt").GetString());
        Assert.Equal(JsonValueKind.Number, sent.RootElement.GetProperty("id").ValueKind);
    }

    [Fact, Trait("Requirement", "mcp-wire")]
    public async Task ListToolsAsync_PromptRegistration_ExposesIndependentWireInventory()
    {
        await using var fixture = await WireFixture.StartAsync(new PromptAssistanceModule());

        var tools = await fixture.Client.ListToolsAsync();

        Assert.Equal(new[] { "prompt_efficiency_metrics", "prompt_evaluate", "prompt_select_instruction" }, tools.Select(tool => tool.Name).Order(StringComparer.Ordinal));
        using var input = JsonDocument.Parse(tools.Single(tool => tool.Name == "prompt_evaluate").JsonSchema.ToString());
        Assert.Equal("object", input.RootElement.GetProperty("type").GetString());
        Assert.Contains("request", input.RootElement.GetProperty("required").EnumerateArray().Select(value => value.GetString()));
        Assert.Equal("string", input.RootElement.GetProperty("properties").GetProperty("request").GetProperty("properties").GetProperty("prompt").GetProperty("type").GetString());
    }


    /// <summary>
    /// Validates disabled-call success fixtures against selected production registrations.
    /// </summary>
    [Theory, Trait("Requirement", "mcp-wire")]
    [InlineData("reviews", "findings_register")]
    [InlineData("prompt-assistance", "prompt_select_instruction")] [InlineData("prompt-assistance", "prompt_evaluate")]
    public async Task CallToolAsync_SuccessFixture_SatisfiesProductionContract(string id, string tool)
    {
        IMcpModule module = id switch
        {
            "reviews" => new Epic.Labs.Reviews.ReviewsModule(),
            "prompt-assistance" => new PromptAssistanceModule(),
            _ => throw new ArgumentOutOfRangeException(nameof(id))
        };
        await using var fixture = await WireFixture.StartAsync(module);

        var result = await fixture.Client.CallToolAsync(
            tool, Epic.Architecture.Tests.CompositionCases.ValidArguments(tool));

        Assert.False(result.IsError == true, string.Join("", result.Content.OfType<TextContentBlock>().Select(block => block.Text)));
        Assert.Single(result.Content.OfType<TextContentBlock>());
    }


    [Theory, Trait("Requirement", "mcp-wire")]
    [InlineData("findings_get")]
    [InlineData("findings_query")] [InlineData("prompt_efficiency_metrics")]
    public async Task CallToolAsync_ReadPrimitive_ProjectsArrangedApplicationState(string tool)
    {
        IMcpModule module = tool.StartsWith("findings", StringComparison.Ordinal) ? new Epic.Labs.Reviews.ReviewsModule() : new PromptAssistanceModule();
        await using var fixture = await WireFixture.StartAsync(module);
        var arguments = new Dictionary<string, object?>();
        string expected;
        switch (tool)
        {
            case "findings_get":
            case "findings_query":
                var finding = await fixture.Services.GetRequiredService<Epic.Labs.Reviews.FindingService>()
                    .RegisterAsync(new("operation-29", "Title 31", "Description 43", "owner-17", "repo-19", "revision-23", 1, "High", "", FixtureIds.Repository), CancellationToken.None);
                arguments[tool == "findings_get" ? "id" : "text"] = tool == "findings_get" ? finding.Id : "Title 31";
                expected = JsonSerializer.Serialize(new { id = finding.Id, operationKey = "operation-29", title = "Title 31", description = "Description 43", registeredAt = finding.RegisteredAt }, ModuleContract.Json);
                if (tool == "findings_query")
                    expected = "[" + expected + "]";
                else
                {
                    var projection = System.Text.Json.Nodes.JsonNode.Parse(expected)!.AsObject();
                    var detail = await fixture.Services.GetRequiredService<Epic.Labs.Reviews.FindingService>()
                        .GetAsync(finding.Id, CancellationToken.None);
                    var options = new JsonSerializerOptions(ModuleContract.Json)
                    {
                        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
                    };
                    projection["detail"] = JsonSerializer.SerializeToNode(detail!.Detail, options);
                    expected = projection.ToJsonString();
                }
                break;
            case "prompt_efficiency_metrics":
                await fixture.Services.GetRequiredService<PromptService>().EvaluateAsync(new("test output"), CancellationToken.None);
                expected = "{\"evaluations\":1,\"characters\":11,\"averageScore\":0.667}";
                break;
            default: throw new ArgumentOutOfRangeException(nameof(tool));
        }

        var result = await fixture.Client.CallToolAsync(tool, arguments);

        Assert.False(result.IsError == true);
        var actual = Assert.Single(result.Content.OfType<TextContentBlock>()).Text;
        Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(System.Text.Json.Nodes.JsonNode.Parse(expected),
            System.Text.Json.Nodes.JsonNode.Parse(actual)), $"Expected {expected}{Environment.NewLine}Actual {actual}");
    }

    [Theory, Trait("Requirement", "mcp-wire")]
    [InlineData("reviews", "findings://recent", "[]")]
    [InlineData("prompt-assistance", "prompt://metrics", "{\"evaluations\":0,\"characters\":0,\"averageScore\":0}")]
    public async Task ReadResourceAsync_ProductionRegistration_ReturnsExactEmptyProjection(string id, string uri, string expected)
    {
        IMcpModule module = id switch
        {
            "reviews" => new Epic.Labs.Reviews.ReviewsModule(),
            "prompt-assistance" => new PromptAssistanceModule(), _ => throw new ArgumentOutOfRangeException(nameof(id))
        };
        await using var fixture = await WireFixture.StartAsync(module);

        var result = await fixture.Client.ReadResourceAsync(uri);

        var resource = Assert.IsType<TextResourceContents>(Assert.Single(result.Contents));
        Assert.Equal(uri, resource.Uri);
        Assert.Equal("application/json", resource.MimeType);
        Assert.Equal(expected, resource.Text);
    }

    [Fact, Trait("Requirement", "mcp-wire")]
    public async Task GetPromptAsync_ProductionRegistration_PreservesCallerTextAfterInstruction()
    {
        await using var fixture = await WireFixture.StartAsync(new PromptAssistanceModule());

        var result = await fixture.Client.GetPromptAsync("prompt_improve", new Dictionary<string, object?> { ["prompt"] = "Write a test" });

        var message = Assert.Single(result.Messages);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(message, ModuleContract.Json));
        Assert.Equal("user", json.RootElement.GetProperty("role").GetString());
        Assert.Equal("text", json.RootElement.GetProperty("content").GetProperty("type").GetString());
        Assert.Equal("State the expected behavior and the evidence that will verify it." + Environment.NewLine + "Write a test",
            json.RootElement.GetProperty("content").GetProperty("text").GetString());
    }

    [Fact, Trait("Requirement", "finding-registration-wire")]
    public async Task CallToolAsync_FindingPullRequest_PreservesThePublicObservationFields()
    {
        await using var fixture = await WireFixture.StartAsync(new Epic.Labs.Reviews.ReviewsModule());
        var pull = JsonNode.Parse("""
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
        var request = JsonSerializer.SerializeToNode(Epic.Architecture.Tests.CompositionCases.ValidArguments("findings_register")["request"],
            ModuleContract.Json)!.AsObject();
        request["pullRequest"] = pull.DeepClone();

        var registered = await fixture.Client.CallToolAsync("findings_register", new Dictionary<string, object?> { ["request"] = request });
        Assert.False(registered.IsError == true, string.Join("", registered.Content.OfType<TextContentBlock>().Select(block => block.Text)));
        var id = JsonNode.Parse(Assert.IsType<TextContentBlock>(Assert.Single(registered.Content)).Text)!["id"]!.GetValue<string>();
        var result = await fixture.Client.CallToolAsync("findings_get", new Dictionary<string, object?> { ["id"] = id });
        Assert.False(result.IsError == true);

        pull["reference"] = "number:42";
        var actual = JsonNode.Parse(Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text)!["detail"]!["pullRequest"];
        Assert.True(JsonNode.DeepEquals(pull, actual), $"Expected {pull}{Environment.NewLine}Actual {actual}");
    }

    [Fact, Trait("Requirement", "finding-registration-wire")]
    public async Task CallToolAsync_RegistrationRejectsLegacyAndConflictingRequests()
    {
        await using var fixture = await WireFixture.StartAsync(new Epic.Labs.Reviews.ReviewsModule());
        var request = new Epic.Labs.Reviews.RegisterFinding("operation-29", "Title 31", "Description 43",
            "owner-17", "repo-19", "revision-23", 1, "High", "", FixtureIds.Repository);
        var legacy = await fixture.Client.CallToolAsync("findings_register", new Dictionary<string, object?>
        {
            ["request"] = new { operationKey = request.OperationKey, title = request.Title, description = request.ShortDescription }
        });
        Assert.True(legacy.IsError);

        var valid = await fixture.Client.CallToolAsync("findings_register", new Dictionary<string, object?> { ["request"] = request });
        Assert.False(valid.IsError == true);
        var conflict = await fixture.Client.CallToolAsync("findings_register", new Dictionary<string, object?>
        {
            ["request"] = request with { OwnerReference = "different-owner" }
        });
        Assert.True(conflict.IsError);
        var query = await fixture.Client.CallToolAsync("findings_query");
        using var rows = JsonDocument.Parse(Assert.Single(query.Content.OfType<TextContentBlock>()).Text);
        Assert.Single(rows.RootElement.EnumerateArray());
    }


    [Fact, Trait("Requirement", "pull-request-review-boundaries")]
    public async Task CallToolAsync_ReviewsAlone_RetainsAndReadsAReviewWithoutWorkspaceServices()
    {
        var provider = new ReviewProvider();
        await using var fixture = await WireFixture.StartAsync(new Epic.Labs.Reviews.ReviewsModule(), provider, provider);
        var workspace = Guid.NewGuid();
        var repository = Guid.NewGuid().ToString("D");
        var organization = InstallationDefaults.OrganizationId.ToString("D");
        await using (var db = await fixture.Services.GetRequiredService<IDbContextFactory<EpicDbContext>>().CreateDbContextAsync())
        {
            db.AddRange(new WorkspaceRow(workspace.ToString("D"), organization, "review", "Review"),
                new RepositoryRow { RepositoryId = repository, OrganizationId = organization, Origin = "Local" },
                new WorkspaceRepositoryRow(repository, workspace.ToString("D"), organization, "Repository", "REPOSITORY", "C:/repo"));
            await db.SaveChangesAsync();
        }
        var catalog = await fixture.Client.CallToolAsync("reviews_catalog", new Dictionary<string, object?> { ["workspaceId"] = workspace });
        Assert.False(catalog.IsError == true);
        var providerRepository = Assert.Single(catalog.StructuredContent!.Value.GetProperty("repositories").EnumerateArray());
        Assert.Equal(repository, providerRepository.GetProperty("repositoryId").GetString());
        Assert.False(Assert.Single(providerRepository.GetProperty("pullRequests").EnumerateArray()).GetProperty("isLocal").GetBoolean());
        var arguments = new Dictionary<string, object?>
        {
            ["workspaceId"] = workspace, ["repositoryId"] = repository, ["identity"] = provider.Observation.Identity
        };
        Assert.True((await fixture.Client.CallToolAsync("reviews_pull_request_detail", arguments)).IsError);
        Assert.Equal(0, provider.DetailReads);
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var reviewed = await fixture.Client.CallToolAsync("reviews_pull_request_review", arguments);
            Assert.False(reviewed.IsError == true);
            Assert.True(reviewed.StructuredContent!.Value.GetProperty("isLocal").GetBoolean());
        }
        var listed = await fixture.Client.CallToolAsync("reviews_list", new Dictionary<string, object?> { ["workspaceId"] = workspace });
        var reference = Assert.Single(listed.StructuredContent!.Value.GetProperty("reviews").EnumerateArray());
        Assert.Equal(repository, reference.GetProperty("repositoryId").GetString());
        Assert.Equal("external:reviews/42", reference.GetProperty("identity").GetProperty("reference").GetString());
        var detail = await fixture.Client.CallToolAsync("reviews_pull_request_detail", arguments);
        Assert.False(detail.IsError == true);
        Assert.Equal(2, detail.StructuredContent!.Value.GetProperty("details").GetProperty("commentCount").GetInt32());
        await using var retained = await fixture.Services.GetRequiredService<IDbContextFactory<EpicDbContext>>().CreateDbContextAsync();
        Assert.Single(await retained.Set<Epic.Labs.Reviews.Domain.PullRequests.PullRequest>().ToListAsync());
        Assert.Single(await retained.Set<WorkspacePullRequestReviewRow>().ToListAsync());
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
        public Task<(PullRequestSnapshotDto Observation, PullRequestEvidenceDto Evidence)> GetDetailsAsync(string origin, PullRequestLocatorDto identity, CancellationToken token)
        {
            DetailReads++;
            return Task.FromResult((Observation, new PullRequestEvidenceDto("Author", "topic", "main", "Description", "Succeeded", [], [], [], [], 0, 0, 2, null)));
        }
    }

    [Fact, Trait("Requirement", "mcp-wire")]
    public async Task CallToolAsync_DeliberatelyInvalidPrompt_ReturnsToolFailure()
    {
        await using var fixture = await WireFixture.StartAsync(new PromptAssistanceModule());

        var result = await fixture.Client.CallToolAsync("prompt_evaluate", new Dictionary<string, object?> { ["request"] = new { prompt = "" } });

        Assert.True(result.IsError);
        Assert.NotEmpty(Assert.Single(result.Content.OfType<TextContentBlock>()).Text);
    }
}

internal sealed class WireFixture : IAsyncDisposable
{
    private readonly IHost host;
    private readonly TemporaryDirectory storage;
    internal McpClient Client { get; private set; } = null!;
    internal RecordingStream ClientWrites { get; }
    internal IServiceProvider Services => host.Services;
    private WireFixture(IHost host, RecordingStream writes, TemporaryDirectory storage)
    {
        this.host = host;
        this.storage = storage;
        ClientWrites = writes;
    }

    internal static async Task<WireFixture> StartAsync(IMcpModule module, IPullRequestQueryService? source = null, IGitOriginQueryService? origins = null)
    {
        var input = new Pipe();
        var output = new Pipe();
        var writes = new RecordingStream(input.Writer.AsStream());
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<ICapabilityAuthorization>(new Epic.Mcp.Host.CapabilityAuthorization(null));
        var mcp = builder.Services.AddMcpServer().WithStreamServerTransport(input.Reader.AsStream(), output.Writer.AsStream());
        var storage = new TemporaryDirectory();
        if (module is Epic.Labs.Reviews.ReviewsModule)
        {
            var path = Path.Combine(storage.Path, "reviews.db");
            await Epic.Infra.Sql.EpicDatabaseMigrator.ApplyAsync(path);
            Epic.Labs.Reviews.ReviewsModule.ConfigureServices(builder.Services, path);
            builder.Services.AddSingleton<IGitOriginQueryService>(origins ?? new Epic.Infra.Git.GitOriginQueryService());
            builder.Services.AddSingleton<IPullRequestQueryService>(source ?? new Epic.Ado.Connector.PullRequests.RoutingPullRequestQueryService([]));
        }
        else
            module.ConfigureServices(builder.Services);
        module.ConfigureMcp(mcp);
        var host = builder.Build();
        var fixture = new WireFixture(host, writes, storage);
        await module.InitializeAsync(host.Services, CancellationToken.None);
        await host.StartAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        fixture.Client = await McpClient.CreateAsync(new StreamTransport(writes, output.Reader.AsStream()),
            cancellationToken: timeout.Token);
        return fixture;
    }

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        await host.StopAsync();
        host.Dispose();
        storage.Dispose();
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
    private readonly MemoryStream recorded = new();
    internal string[] Lines => Encoding.UTF8.GetString(recorded.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries);
    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() => inner.Flush();
    public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
    public override void Write(byte[] buffer, int offset, int count) { recorded.Write(buffer, offset, count); inner.Write(buffer, offset, count); }
    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        recorded.Write(buffer.Span);
        await inner.WriteAsync(buffer, cancellationToken);
    }
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    protected override void Dispose(bool disposing) { if (disposing) { recorded.Dispose(); inner.Dispose(); } base.Dispose(disposing); }
}

/// <summary>
/// Frames SDK messages as JSON lines and projects incoming frames without using SDK serialization helpers.
/// </summary>
internal sealed class JsonStreamSession : ITransport
{
    private readonly Stream input;
    private readonly StreamReader reader;
    private readonly CancellationTokenSource stopping = new();
    private readonly Channel<JsonRpcMessage> messages = Channel.CreateUnbounded<JsonRpcMessage>();
    private readonly Task pump;
    public string? SessionId => null;
    public ChannelReader<JsonRpcMessage> MessageReader => messages.Reader;

    internal JsonStreamSession(Stream input, Stream output)
    {
        this.input = input;
        reader = new(output, new UTF8Encoding(false));
        pump = ReadAsync();
    }

    public async Task SendMessageAsync(JsonRpcMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message, message.GetType(), ModuleContract.Json) + "\n");
        await input.WriteAsync(bytes, cancellationToken);
        await input.FlushAsync(cancellationToken);
    }

    private async Task ReadAsync()
    {
        try
        {
            while (await reader.ReadLineAsync(stopping.Token) is { } line)
            {
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                var type = root.TryGetProperty("method", out _) ?
                    (root.TryGetProperty("id", out _) ? typeof(JsonRpcRequest) : typeof(JsonRpcNotification)) :
                    (root.TryGetProperty("error", out _) ? typeof(JsonRpcError) : typeof(JsonRpcResponse));
                var message = (JsonRpcMessage?)JsonSerializer.Deserialize(line, type, ModuleContract.Json)
                    ?? throw new JsonException("Null server frame.");
                await messages.Writer.WriteAsync(message, stopping.Token);
            }
            messages.Writer.TryComplete();
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested) { messages.Writer.TryComplete(); }
        catch (Exception error) { messages.Writer.TryComplete(error); }
    }

    public async ValueTask DisposeAsync()
    {
        await stopping.CancelAsync();
        await pump;
        reader.Dispose();
        await input.DisposeAsync();
        stopping.Dispose();
    }
}
