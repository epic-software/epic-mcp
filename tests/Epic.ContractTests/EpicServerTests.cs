using System.ComponentModel;
using System.IO.Pipelines;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.RateLimiting;
using Epic.Mcp;
using Epic.Mcp.Host;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

// MCPEXP003: the probe app resource is declared through the experimental MCP Apps API, as the production resources are.
#pragma warning disable MCPEXP003

namespace Epic.ContractTests;

/// <summary>
/// Verifies over the wire what every Epic host tells a client about itself, its lists and its limits.
/// </summary>
[Property("Boundary", "Contract")]
[ParallelGroup("Epic server wire")]
public sealed class EpicServerTests
{
    private const string Handshake = "2025-11-25";
    private const string PerRequest = "2026-07-28";
    private const string AppUri = "ui://probe/app.html";
    private const string ScriptUri = "epic://probe/renderer.js";
    private const string DataUri = "probe://data";

    private static readonly ClientCapabilities s_apps = JsonSerializer.Deserialize<ClientCapabilities>(
        """{"extensions":{"io.modelcontextprotocol/ui":{"mimeTypes":["text/html;profile=mcp-app"]}}}""")!;

    private static Task<ProbeHost> Sut(string protocolVersion, ClientCapabilities? capabilities = null) =>
        ProbeHost.StartAsync(protocolVersion, capabilities);

    /// <summary>
    /// A client is told the name, title, version, description and website of Epic on both protocol revisions.
    /// </summary>
    /// <param name="protocolVersion">The revision the client connects with.</param>
    [Test, Property("Requirement", "mcp-server-identity")]
    [Arguments(Handshake)]
    [Arguments(PerRequest)]
    public async Task Connect_AnyRevision_IdentifiesEpicWithItsVersion(string protocolVersion)
    {
        // Arrange
        Implementation expected = ServerIdentity.Create();

        // Act
        await using ProbeHost host = await Sut(protocolVersion);
        Implementation actual = host.Client.ServerInfo!;

        // Assert
        await Assert.That(host.Client.NegotiatedProtocolVersion).IsEqualTo(protocolVersion);
        await Assert.That(actual.Name).IsEqualTo("epic");
        await Assert.That(actual.Title).IsEqualTo("Epic");
        await Assert.That(actual.Version).IsEqualTo(expected.Version);
        await Assert.That(actual.Version).Matches(new Regex(@"^\d+\.\d+\.\d+"));
        await Assert.That(actual.Version).IsNotEqualTo("1.0.0.0");
        await Assert.That(actual.Description).IsEqualTo(expected.Description);
        await Assert.That(actual.WebsiteUrl).IsEqualTo("https://github.com/epic-software/epic-mcp");
    }

    /// <summary>
    /// The lists are fixed after startup, so no change notification is advertised and a list may be kept for a while.
    /// </summary>
    /// <param name="protocolVersion">The revision the client connects with.</param>
    [Test, Property("Requirement", "mcp-fixed-lists")]
    [Arguments(Handshake)]
    [Arguments(PerRequest)]
    public async Task Lists_AnyRevision_AdvertiseNoChangeNotificationAndCarryCacheHints(string protocolVersion)
    {
        // Arrange
        await using ProbeHost host = await Sut(protocolVersion);

        // Act
        ListToolsResult tools = await host.Client.ListToolsAsync(new ListToolsRequestParams());
        ListResourcesResult resources = await host.Client.ListResourcesAsync(new ListResourcesRequestParams());

        // Assert
        await Assert.That(host.Client.ServerCapabilities.Tools!.ListChanged).IsFalse();
        await Assert.That(host.Client.ServerCapabilities.Resources!.ListChanged).IsFalse();
        await Assert.That(tools.Tools).IsNotEmpty();
        await Assert.That(tools.TimeToLive).IsEqualTo(TimeSpan.FromMinutes(5));
        await Assert.That(tools.CacheScope).IsEqualTo(CacheScope.Private);
        await Assert.That(resources.TimeToLive).IsEqualTo(TimeSpan.FromMinutes(5));
        await Assert.That(resources.CacheScope).IsEqualTo(CacheScope.Private);
    }

    /// <summary>
    /// What discovery states is fixed after startup, as the lists are, so its result may be kept as long.
    /// </summary>
    [Test, Property("Requirement", "mcp-fixed-lists")]
    public async Task Discover_PerRequestRevision_MayBeKeptAsLongAsAList()
    {
        // Arrange
        await using ProbeHost host = await Sut(PerRequest);

        // Act
        JsonRpcResponse response = await host.Client.SendRequestAsync(
            new JsonRpcRequest { Id = new RequestId("discover-probe"), Method = RequestMethods.ServerDiscover });
        JsonObject result = response.Result!.AsObject();

        // Assert
        await Assert.That(result["supportedVersions"]!.AsArray().Select(version => version!.GetValue<string>())).Contains(PerRequest);
        await Assert.That(result["ttlMs"]!.GetValue<long>()).IsEqualTo(300_000L);
        await Assert.That(result["cacheScope"]!.GetValue<string>()).IsEqualTo("private");
    }

    /// <summary>
    /// A client that cannot display an app view is offered the view and the data, not the script the view loads.
    /// </summary>
    /// <param name="protocolVersion">The revision the client connects with.</param>
    [Test, Property("Requirement", "mcp-app-only-resources")]
    [Arguments(Handshake)]
    [Arguments(PerRequest)]
    public async Task Resources_ClientWithoutApps_OmitAndRefuseTheAppScript(string protocolVersion)
    {
        // Arrange
        await using ProbeHost host = await Sut(protocolVersion);

        // Act
        IList<McpClientResource> listed = await host.Client.ListResourcesAsync();
        Func<Task> read = () => host.Client.ReadResourceAsync(ScriptUri).AsTask();

        // Assert
        await Assert.That(listed.Select(resource => resource.Uri).Order(StringComparer.Ordinal))
            .IsEquivalentTo(new[] { DataUri, AppUri }, CollectionOrdering.Matching);
        McpProtocolException refused = (await Assert.That(read).ThrowsExactly<McpProtocolException>())!;
        await Assert.That(refused.ErrorCode).IsEqualTo(McpErrorCode.InvalidParams);
        await Assert.That(refused.Message).Contains($"'{ScriptUri}' is code for the Epic app view. " +
            "This client did not declare MCP Apps support, so the resource is not offered here.", StringComparison.Ordinal);
        await Assert.That((await host.Client.ReadResourceAsync(AppUri)).Contents).HasSingleItem();
        await Assert.That((await host.Client.ReadResourceAsync(DataUri)).Contents).HasSingleItem();
    }

    /// <summary>
    /// A client that renders the app view is offered the script and can read it.
    /// </summary>
    /// <param name="protocolVersion">The revision the client connects with.</param>
    [Test, Property("Requirement", "mcp-app-only-resources")]
    [Arguments(Handshake)]
    [Arguments(PerRequest)]
    public async Task Resources_ClientWithApps_ListAndServeTheAppScript(string protocolVersion)
    {
        // Arrange
        await using ProbeHost host = await Sut(protocolVersion, s_apps);

        // Act
        IList<McpClientResource> listed = await host.Client.ListResourcesAsync();
        ReadResourceResult script = await host.Client.ReadResourceAsync(ScriptUri);

        // Assert
        await Assert.That(listed.Select(resource => resource.Uri).Order(StringComparer.Ordinal))
            .IsEquivalentTo(new[] { ScriptUri, DataUri, AppUri }, CollectionOrdering.Matching);
        TextResourceContents contents = await Assert.That(script.Contents.OfType<TextResourceContents>()).HasSingleItem();
        await Assert.That(contents.Text).IsEqualTo("render()");
    }

    /// <summary>
    /// Publishing has its own small budget: the call after the burst is refused with the time to wait, and other tools keep working.
    /// </summary>
    [Test, Property("Requirement", "publishing-budget")]
    public async Task CallToolAsync_PublishingBeyondTheBurst_IsRefusedWithTheTimeToWait()
    {
        // Arrange
        await using ProbeHost host = await Sut(PerRequest);
        for (var call = 0; call < RateLimitedAuthorization.PublishBurst; call++)
        {
            CallToolResult published = await host.Client.CallToolAsync("probe_publish");
            await Assert.That(published.IsError == true).IsFalse().Because(Text(published));
        }

        // Act
        CallToolResult refused = await host.Client.CallToolAsync("probe_publish");
        CallToolResult read = await host.Client.CallToolAsync("probe_read");

        // Assert
        await Assert.That(refused.IsError).IsTrue();
        await Assert.That(Text(refused)).Contains("Publishing limit reached. Nothing was published. Wait 10 seconds, " +
            "then repeat the call with the same arguments.", StringComparison.Ordinal);
        await Assert.That(read.IsError == true).IsFalse().Because(Text(read));
        await Assert.That(host.Published).IsEqualTo(RateLimitedAuthorization.PublishBurst);
    }

    private static string Text(CallToolResult result) => string.Join(" ", result.Content.OfType<TextContentBlock>().Select(block => block.Text));

    /// <summary>
    /// Serves probe tools and resources through the production server configuration over in-process streams.
    /// </summary>
    private sealed class ProbeHost : IAsyncDisposable
    {
        private readonly IHost _host;
        private readonly RateLimitedAuthorization _authorization;
        private readonly ProbeTools _tools;

        private ProbeHost(IHost host, RateLimitedAuthorization authorization, ProbeTools tools)
        {
            _host = host;
            _authorization = authorization;
            _tools = tools;
        }

        internal McpClient Client { get; private set; } = null!;

        internal int Published => _tools.Published;

        internal static async Task<ProbeHost> StartAsync(string protocolVersion, ClientCapabilities? capabilities)
        {
            var input = new Pipe();
            var output = new Pipe();
            // The production budgets, with a publishing bucket that never refills so the refusal does not depend on the clock.
            var authorization = new RateLimitedAuthorization(new CapabilityAuthorization(null),
                new FixedWindowRateLimiter(new() { PermitLimit = 500, Window = TimeSpan.FromSeconds(1), QueueLimit = 0, AutoReplenishment = true }),
                new TokenBucketRateLimiter(new()
                {
                    TokenLimit = RateLimitedAuthorization.PublishBurst,
                    TokensPerPeriod = 1,
                    ReplenishmentPeriod = RateLimitedAuthorization.PublishReplenishment,
                    QueueLimit = 0,
                    AutoReplenishment = false
                }));
            var tools = new ProbeTools(authorization);
            HostApplicationBuilder builder = Host.CreateApplicationBuilder();
            builder.Logging.ClearProviders();
            var app = McpServerResource.Create(() => "<!doctype html>", new()
            {
                Name = "probe_app",
                UriTemplate = AppUri,
                MimeType = McpApps.HtmlMimeType
            });
            McpApps.SetResourceUi(app, new() { Csp = new() });
            builder.Services.AddEpicServer()
                .WithStreamServerTransport(input.Reader.AsStream(), output.Writer.AsStream())
                .WithTools(tools)
                .WithResources([
                    app,
                    McpServerResource.Create(() => "render()", new() { Name = "probe_renderer", UriTemplate = ScriptUri, MimeType = "text/javascript" }),
                    McpServerResource.Create(() => "[]", new() { Name = "probe_data", UriTemplate = DataUri, MimeType = "application/json" })])
                .WithMcpApps();
            IHost host = builder.Build();
            var probe = new ProbeHost(host, authorization, tools);
            await host.StartAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            probe.Client = await McpClient.CreateAsync(new StreamClientTransport(input.Writer.AsStream(), output.Reader.AsStream()),
                new McpClientOptions { Capabilities = capabilities, ProtocolVersion = protocolVersion }, cancellationToken: timeout.Token);
            return probe;
        }

        public async ValueTask DisposeAsync()
        {
            await Client.DisposeAsync();
            await _host.StopAsync();
            _host.Dispose();
            _authorization.Dispose();
        }
    }

    [McpServerToolType]
    internal sealed class ProbeTools(ICapabilityAuthorization authorization)
    {
        private int _published;

        internal int Published => Volatile.Read(ref _published);

        [McpServerTool(Name = "probe_publish", ReadOnly = false)]
        [Description("Demands the publishing capability, as a tool that posts to a provider does.")]
        public CallToolResult Publish()
        {
            authorization.Demand(RateLimitedAuthorization.PublishingActions.Single());
            Interlocked.Increment(ref _published);
            return ToolResults.Ok(new { published = true });
        }

        [McpServerTool(Name = "probe_read", ReadOnly = true)]
        [Description("Demands a capability that publishes nothing.")]
        public CallToolResult Read()
        {
            authorization.Demand("probe.read");
            return ToolResults.Ok(new { read = true });
        }
    }
}
