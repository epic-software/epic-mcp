using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

// MCPEXP003: the probe tools declare app visibility through the experimental MCP Apps API, as the production tools do.
#pragma warning disable MCPEXP003

namespace Epic.ContractTests;

/// <summary>
/// Verifies over the wire what the host does with a tool call before a module's tool runs.
/// </summary>
[Property("Boundary", "Contract")]
[ParallelGroup("Tool boundary wire")]
public sealed class ToolBoundaryTests
{
    private const string Workspace = "3f2504e0-4f89-41d3-9a0c-0305e82c3301";

    private static readonly ClientCapabilities s_apps = JsonSerializer.Deserialize<ClientCapabilities>(
        """{"extensions":{"io.modelcontextprotocol/ui":{"mimeTypes":["text/html;profile=mcp-app"]}}}""")!;

    private static Task<WireFixture> Sut(ClientCapabilities? capabilities = null, ProbeRuns? runs = null) =>
        WireFixture.StartAsync(new ProbeModule(runs ?? new ProbeRuns()), capabilities: capabilities);

    /// <summary>
    /// A client that hands every listed tool to the model is not offered a tool declared for the app view alone.
    /// </summary>
    [Test, Property("Requirement", "mcp-app-only-tools")]
    public async Task ListToolsAsync_ClientWithoutApps_OmitsTheAppOnlyTool()
    {
        // Arrange
        await using WireFixture fixture = await Sut();

        // Act
        IList<McpClientTool> actual = await fixture.Client.ListToolsAsync();

        // Assert
        await Assert.That(actual.Select(tool => tool.Name).Order(StringComparer.Ordinal))
            .IsEquivalentTo(new[] { "probe_both", "probe_read", "probe_typed" }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// A client that renders the app view is offered every tool, with the declaration its host applies.
    /// </summary>
    [Test, Property("Requirement", "mcp-app-only-tools")]
    public async Task ListToolsAsync_ClientWithApps_ListsTheAppOnlyTool()
    {
        // Arrange
        await using WireFixture fixture = await Sut(s_apps);

        // Act
        IList<McpClientTool> actual = await fixture.Client.ListToolsAsync();

        // Assert
        await Assert.That(actual.Select(tool => tool.Name).Order(StringComparer.Ordinal))
            .IsEquivalentTo(new[] { "probe_app_only", "probe_both", "probe_read", "probe_typed" }, CollectionOrdering.Matching);
        McpClientTool appOnly = actual.Single(tool => tool.Name == "probe_app_only");
        await Assert.That(appOnly.ProtocolTool.Meta!["ui"]!["visibility"]!.AsArray().Select(value => value!.GetValue<string>()))
            .IsEquivalentTo(new[] { "app" }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// A call to a hidden tool is refused with the reason and the tool does not run.
    /// </summary>
    [Test, Property("Requirement", "mcp-app-only-tools")]
    public async Task CallToolAsync_AppOnlyToolFromClientWithoutApps_IsRefusedBeforeTheToolRuns()
    {
        // Arrange
        var runs = new ProbeRuns();
        await using WireFixture fixture = await Sut(runs: runs);

        // Act
        CallToolResult actual = await fixture.Client.CallToolAsync("probe_app_only");

        // Assert
        await Assert.That(actual.IsError).IsTrue();
        await Assert.That(Text(actual)).IsEqualTo("'probe_app_only' is available only inside the Epic app view. " +
            "This client did not declare MCP Apps support, so the tool is not offered here.");
        await Assert.That(actual.StructuredContent!.Value.GetProperty("writeOutcome").GetString()).IsEqualTo("Rejected");
        await Assert.That(runs.Count).IsEqualTo(0);
    }

    /// <summary>
    /// The same call from a client that renders the app view reaches the tool.
    /// </summary>
    [Test, Property("Requirement", "mcp-app-only-tools")]
    public async Task CallToolAsync_AppOnlyToolFromClientWithApps_RunsTheTool()
    {
        // Arrange
        await using WireFixture fixture = await Sut(s_apps);

        // Act
        CallToolResult actual = await fixture.Client.CallToolAsync("probe_app_only");

        // Assert
        await Assert.That(actual.IsError == true).IsFalse().Because(Text(actual));
        await Assert.That(actual.StructuredContent!.Value.GetProperty("ran").GetBoolean()).IsTrue();
    }

    /// <summary>
    /// Arguments the tool cannot bind are answered with the argument, what it must be and what was received.
    /// </summary>
    /// <param name="arguments">The arguments of one call as a JSON object.</param>
    /// <param name="expected">The problem sentences the answer must hold.</param>
    [Test, Property("Requirement", "mcp-argument-errors")]
    [Arguments("""{}""", "'workspaceId' is required.")]
    [Arguments("""{"workspaceId":"not-an-id"}""",
        "'workspaceId' must be a UUID string such as 3f2504e0-4f89-41d3-9a0c-0305e82c3301; got a string that is not a UUID.")]
    [Arguments("""{"workspaceId":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","pageSize":"many"}""",
        "'pageSize' must be an integer; got a string that is not a number.")]
    [Arguments("""{"workspaceId":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","verdict":true}""", "'verdict' must be a string; got a boolean.")]
    [Arguments("""{"workspaceId":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","workspace_id":"x"}""",
        "'workspace_id' is not a parameter of this tool. Its parameters are: workspaceId, request, pageSize, verdict.")]
    [Arguments("""{"workspaceId":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","request":{"title":"Title","line":"first"}}""",
        "'request.line' must be an integer; got a string that is not a number.")]
    public async Task CallToolAsync_ArgumentsTheToolCannotBind_SaysWhatToCorrect(string arguments, string expected)
    {
        // Arrange
        var runs = new ProbeRuns();
        await using WireFixture fixture = await Sut(runs: runs);

        // Act
        CallToolResult actual = await fixture.Client.CallToolAsync("probe_read", Arguments(arguments));

        // Assert
        await Assert.That(actual.IsError).IsTrue();
        await Assert.That(Text(actual)).IsEqualTo($"Invalid arguments for 'probe_read'. {expected} Correct the arguments and call the tool again.");
        await Assert.That(actual.StructuredContent!.Value.GetProperty("writeOutcome").GetString()).IsEqualTo("Rejected");
        await Assert.That(runs.Count).IsEqualTo(0);
    }

    /// <summary>
    /// Arguments the tool can bind reach it unchanged, including what only the tool itself can judge.
    /// </summary>
    /// <param name="arguments">The arguments of one call as a JSON object.</param>
    /// <param name="pageSize">The page size the tool must receive.</param>
    /// <param name="verdict">The verdict the tool must receive.</param>
    [Test, Property("Requirement", "mcp-argument-errors")]
    [Arguments("""{"workspaceId":"3f2504e0-4f89-41d3-9a0c-0305e82c3301"}""", 10, "Accepted")]
    [Arguments("""{"workspaceId":"3F2504E0-4F89-41D3-9A0C-0305E82C3301","pageSize":"25","verdict":"dismissed"}""", 25, "Dismissed")]
    [Arguments("""{"workspaceId":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","verdict":" Dismissed "}""", 10, "Dismissed")]
    [Arguments("""{"workspaceId":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","verdict":"1"}""", 10, "Dismissed")]
    [Arguments("""{"workspaceId":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","request":{"title":"Title","unknownMember":true},"verdict":1}""", 10, "Dismissed")]
    [Arguments("""{"workspaceId":"3f2504e0-4f89-41d3-9a0c-0305e82c3301","request":null,"pageSize":7}""", 7, "Accepted")]
    public async Task CallToolAsync_ArgumentsTheToolCanBind_ReachTheTool(string arguments, int pageSize, string verdict)
    {
        // Arrange
        await using WireFixture fixture = await Sut();

        // Act
        CallToolResult actual = await fixture.Client.CallToolAsync("probe_read", Arguments(arguments));

        // Assert
        await Assert.That(actual.IsError == true).IsFalse().Because(Text(actual));
        JsonElement received = actual.StructuredContent!.Value;
        await Assert.That(received.GetProperty("workspaceId").GetString()).IsEqualTo(Workspace);
        await Assert.That(received.GetProperty("pageSize").GetInt32()).IsEqualTo(pageSize);
        await Assert.That(received.GetProperty("verdict").GetString()).IsEqualTo(verdict);
    }

    /// <summary>
    /// A tool that declares its output shape keeps that promise: its refusal carries text and no other structure.
    /// </summary>
    [Test, Property("Requirement", "mcp-argument-errors")]
    public async Task CallToolAsync_BrokenArgumentsForToolWithOutputSchema_ReturnsTextAlone()
    {
        // Arrange
        await using WireFixture fixture = await Sut();

        // Act
        CallToolResult actual = await fixture.Client.CallToolAsync("probe_typed", Arguments("""{"count":"several"}"""));

        // Assert
        await Assert.That(actual.IsError).IsTrue();
        await Assert.That(Text(actual)).IsEqualTo("Invalid arguments for 'probe_typed'. 'count' must be an integer; got a string that is not a number. " +
            "Correct the arguments and call the tool again.");
        await Assert.That(actual.StructuredContent).IsNull();
    }

    /// <summary>
    /// A tool the server does not have keeps the protocol error of the SDK.
    /// </summary>
    [Test, Property("Requirement", "mcp-argument-errors")]
    public async Task CallToolAsync_UnknownTool_KeepsTheProtocolError()
    {
        // Arrange
        await using WireFixture fixture = await Sut();

        // Act
        Func<Task> act = () => fixture.Client.CallToolAsync("probe_missing", Arguments("""{"extra":1}""")).AsTask();

        // Assert
        McpProtocolException error = (await Assert.That(act).ThrowsExactly<McpProtocolException>())!;
        await Assert.That(error.ErrorCode).IsEqualTo(McpErrorCode.InvalidParams);
    }

    private static string Text(CallToolResult result) => string.Join(" ", result.Content.OfType<TextContentBlock>().Select(block => block.Text));

    private static Dictionary<string, object?> Arguments(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.EnumerateObject().ToDictionary(property => property.Name, property => (object?)property.Value.Clone());
    }

    /// <summary>
    /// Counts the probe tools that ran in one host.
    /// </summary>
    internal sealed class ProbeRuns
    {
        private int _count;

        internal int Count => Volatile.Read(ref _count);

        internal void Add() => Interlocked.Increment(ref _count);
    }

    private sealed class ProbeModule(ProbeRuns runs) : IMcpModule
    {
        public string Id => "tool-boundary";
        public IReadOnlyCollection<McpFeature> Features => [];
        public IReadOnlyCollection<ModuleCapability> Capabilities => [];
        public void ConfigureServices(IServiceCollection services) => services.AddSingleton(runs);
        public void ConfigureMcp(IMcpServerBuilder server) => server.WithTools<ProbeTools>().WithMcpApps();
        public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }

    [JsonConverter(typeof(JsonStringEnumConverter<ProbeVerdict>))]
    internal enum ProbeVerdict
    {
        Accepted,
        Dismissed
    }

    internal sealed record ProbeRequest(string Title, int Line = 0);

    internal sealed record ProbeAnswer(int Count);

    [McpServerToolType]
    internal sealed class ProbeTools(ProbeRuns runs)
    {
        [McpServerTool(Name = "probe_read", ReadOnly = true)]
        [Description("Echoes the arguments it received.")]
        public CallToolResult Read(Guid workspaceId, ProbeRequest? request = null, int pageSize = 10, ProbeVerdict verdict = ProbeVerdict.Accepted)
        {
            runs.Add();
            return ToolResults.Ok(new { workspaceId, title = request?.Title, pageSize, verdict = verdict.ToString() });
        }

        [McpServerTool(Name = "probe_app_only", ReadOnly = true)]
        [Description("Runs for the app view alone.")]
        [McpAppUi(ResourceUri = "ui://probe/app.html", Visibility = [McpUiToolVisibility.App])]
        public CallToolResult AppOnly()
        {
            runs.Add();
            return ToolResults.Ok(new { ran = true });
        }

        [McpServerTool(Name = "probe_both", ReadOnly = true)]
        [Description("Runs for the model and the app view.")]
        [McpAppUi(ResourceUri = "ui://probe/app.html", Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
        public static CallToolResult Both() => ToolResults.Ok(new { ran = true });

        [McpServerTool(Name = "probe_typed", ReadOnly = true, UseStructuredContent = true)]
        [Description("Returns a declared shape.")]
        public static ProbeAnswer Typed(int count) => new(count);
    }
}
