using System.IO.Pipelines;
using System.Text.Json;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn;
using Epic.Infra.Hosted.SignIn.Cache;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Modules.Index;
using Epic.Testing;
using Epic.UnitTests;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// The Index module in connected mode behind the real MCP pipeline, with a host that a test supplies and a log that
/// the test can read.
/// </summary>
internal sealed class ConnectedIndexServer : IAsyncDisposable
{
    private readonly IHost _host;
    private readonly HostTransport _transport;

    private ConnectedIndexServer(IHost host, HostTransport transport, McpClient client, FailureLogCapture log)
    {
        _host = host;
        Services = host.Services;
        _transport = transport;
        Client = client;
        Log = log;
    }

    internal McpClient Client { get; }

    /// <summary>
    /// Gets the services of the server, as the program composes them for connected mode.
    /// </summary>
    internal IServiceProvider Services { get; }

    /// <summary>
    /// Gets every log entry of the server, of every category and level.
    /// </summary>
    internal FailureLogCapture Log { get; }

    /// <summary>
    /// Starts the server.
    /// </summary>
    /// <param name="remote">Everything that the network holds.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <param name="tokens">The token source. Without one, a fixed token is used, unless <paramref name="store"/> is given.</param>
    /// <param name="store">The kept sign-in. With one, the server uses the token source that the program runs with.</param>
    internal static async Task<ConnectedIndexServer> StartAsync(HttpMessageHandler remote, CancellationToken cancellationToken,
        IHostAccessTokens? tokens = null, IHostTokenStore? store = null)
    {
        var module = new IndexModule(ConnectedIndex.Settings);
        var log = new FailureLogCapture();
        var transport = new HostTransport(remote, TimeSpan.FromSeconds(30));
        var input = new Pipe();
        var output = new Pipe();
        HostApplicationBuilder builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders().SetMinimumLevel(LogLevel.Trace).AddProvider(log);
        builder.Services.AddSingleton<ICapabilityAuthorization>(new CapabilityAuthorization(null));
        if (store is null)
        {
            ConnectedIndex.Register(builder.Services, transport, tokens ?? new FixedHostTokens(ConnectedIndex.Token));
        }
        else
        {
            builder.Services.AddSingleton(transport);
            builder.Services.AddSingleton(store);
        }
        IMcpServerBuilder mcp = builder.Services.AddMcpServer().WithStreamServerTransport(input.Reader.AsStream(), output.Writer.AsStream())
            .WithToolBoundary().WithAppResourceBoundary();
        module.ConfigureServices(builder.Services);
        module.ConfigureMcp(mcp);
        IHost host = builder.Build();
        await module.InitializeAsync(host.Services, cancellationToken);
        await host.StartAsync(cancellationToken);
        // The client declares MCP Apps support, as the Epic app view does, so the tools that only the view may call are offered.
        ClientCapabilities? capabilities = JsonSerializer.Deserialize<ClientCapabilities>(
            """{"extensions":{"io.modelcontextprotocol/ui":{"mimeTypes":["text/html;profile=mcp-app"]}}}""");
        McpClient client = await McpClient.CreateAsync(new StreamClientTransport(input.Writer.AsStream(), output.Reader.AsStream()),
            new McpClientOptions { Capabilities = capabilities }, cancellationToken: cancellationToken);
        return new(host, transport, client, log);
    }

    /// <summary>
    /// Calls a tool with the members of an object as its arguments.
    /// </summary>
    internal async Task<CallToolResult> CallAsync(string tool, object arguments, CancellationToken cancellationToken) =>
        await Client.CallToolAsync(tool,
            JsonSerializer.SerializeToElement(arguments, ModuleContract.Json).EnumerateObject()
                .ToDictionary(member => member.Name, member => (object?)member.Value),
            cancellationToken: cancellationToken);

    /// <summary>
    /// Reads the failure of a tool result: its kind, its code and whether a write was stored.
    /// </summary>
    internal static (string? Kind, string? Code, string? WriteOutcome) FailureOf(CallToolResult result) =>
        result.Meta?[ToolResults.FailureKey] is { } failure
            ? (failure["failure"]?.GetValue<string>(), failure["code"]?.GetValue<string>(), failure["writeOutcome"]?.GetValue<string>())
            : (null, null, null);

    /// <summary>
    /// Reads the message of a failed tool result.
    /// </summary>
    internal static string MessageOf(CallToolResult result) =>
        string.Join(" ", result.Content.OfType<TextContentBlock>().Select(block => block.Text));

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        await _host.StopAsync();
        _host.Dispose();
        _transport.Dispose();
        Log.Dispose();
    }
}
