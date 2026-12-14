using System.Collections.Concurrent;
using System.IO.Pipelines;
using System.Text.Json;
using Epic.Index;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn;
using Epic.Infra.Hosted.SignIn.Cache;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Modules.Index;
using Epic.Modules.Index.Composition;
using Epic.Testing;
using Epic.UnitTests;
using Epic.Workspace.Data.Sql;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// The Index module of a connected installation behind the real MCP pipeline, with a host that a test supplies, a
/// local database that a test may supply and a log that the test can read.
/// </summary>
internal sealed class ConnectedIndexServer : IAsyncDisposable
{
    private readonly IHost _host;
    private readonly HostTransport _transport;

    private ConnectedIndexServer(IHost host, HostTransport transport, McpClient client, FailureLogCapture log, IReadOnlyCollection<string> asked)
    {
        _host = host;
        Services = host.Services;
        _transport = transport;
        Client = client;
        Log = log;
        Asked = asked;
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
    /// Gets every question that the client was asked to put to the person, in order.
    /// </summary>
    internal IReadOnlyCollection<string> Asked { get; }

    /// <summary>
    /// Starts the server.
    /// </summary>
    /// <remarks>A start that fails or is cancelled releases everything it made and <paramref name="remote"/>, as the server does at its end.</remarks>
    /// <param name="remote">Everything that the network holds.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <param name="tokens">The token source. Without one, a fixed token is used, unless <paramref name="store"/> is given.</param>
    /// <param name="store">The kept sign-in. With one, the server uses the token source that the program runs with.</param>
    /// <param name="localDatabase">
    /// The prepared database of the local storage. Without one, the local storage names a database that does not
    /// exist, which a test of the connected storage never opens.
    /// </param>
    /// <param name="authorization">What the installation allows and how fast. Without one, every action is allowed and nothing is limited.</param>
    /// <param name="answer">What the person answers to each question, such as <c>accept</c>. Without one, the client cannot ask.</param>
    internal static async Task<ConnectedIndexServer> StartAsync(HttpMessageHandler remote, CancellationToken cancellationToken,
        IHostAccessTokens? tokens = null, IHostTokenStore? store = null, string? localDatabase = null, ICapabilityAuthorization? authorization = null,
        string? answer = null)
    {
        var log = new FailureLogCapture();
        var transport = new HostTransport(remote, TimeSpan.FromSeconds(30));
        IHost? host = null;
        try
        {
            var input = new Pipe();
            var output = new Pipe();
            host = Build(transport, log, input, output, tokens, store, localDatabase, authorization);
            await host.StartAsync(cancellationToken);
            var asked = new ConcurrentQueue<string>();
            McpClient client = await McpClient.CreateAsync(new StreamClientTransport(input.Writer.AsStream(), output.Reader.AsStream()),
                ClientOptions(answer, asked), cancellationToken: cancellationToken);
            return new(host, transport, client, log, asked);
        }
        catch
        {
            // No caller has the server yet, so nobody else can release what was made of it.
            await ReleaseAsync(host, transport, log);
            throw;
        }
    }

    // The program of a connected installation with the Index module, over two pipes in place of the standard streams.
    private static IHost Build(HostTransport transport, FailureLogCapture log, Pipe input, Pipe output, IHostAccessTokens? tokens,
        IHostTokenStore? store, string? localDatabase, ICapabilityAuthorization? authorization)
    {
        IndexModule module = LocalIndexModule.Create(NoDatabase.Path, ConnectedIndex.Settings);
        HostApplicationBuilder builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders().SetMinimumLevel(LogLevel.Trace).AddProvider(log);
        builder.Services.AddSingleton(authorization ?? new CapabilityAuthorization(null));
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
        // The local storage is the database of the test, as the standalone tests supply it. The module's own
        // initialization checks the database of this PC, which a test does not have; the process tests cover it.
        string database = localDatabase ?? Path.Combine(Path.GetTempPath(), Path.GetRandomFileName(), "epic.db");
        var local = new IndexTestApplication(new IndexTestStore(database, new SqliteWorkspaceCatalogQueryService(database)));
        builder.Services.AddSingleton<IIndexCatalogs>(local.Catalogs);
        builder.Services.AddSingleton<IIndexAccess>(local.Catalogs);
        builder.Services.AddSingleton<IIndexDocuments>(local.Documents);
        builder.Services.AddSingleton(local.Summaries);
        builder.Services.AddSingleton<IIndexDossiers>(local.Dossiers);
        builder.Services.AddSingleton(local.Changes);
        builder.Services.AddSingleton(local.Receipts);
        module.ConfigureMcp(mcp);
        return builder.Build();
    }

    private static McpClientOptions ClientOptions(string? answer, ConcurrentQueue<string> asked)
    {
        // The client declares MCP Apps support, as the Epic app view does, so the tools that only the view may call are offered.
        ClientCapabilities? capabilities = JsonSerializer.Deserialize<ClientCapabilities>(
            """{"extensions":{"io.modelcontextprotocol/ui":{"mimeTypes":["text/html;profile=mcp-app"]}}}""");
        var options = new McpClientOptions { Capabilities = capabilities };
        if (answer is not null)
        {
            options.Capabilities!.Elicitation = new ElicitationCapability { Form = new() };
            options.Handlers = new McpClientHandlers
            {
                ElicitationHandler = (request, _) =>
                {
                    asked.Enqueue(request?.Message ?? "");
                    return ValueTask.FromResult(new ElicitResult { Action = answer });
                }
            };
        }

        return options;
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
        try
        {
            await Client.DisposeAsync();
        }
        finally
        {
            await ReleaseAsync(_host, _transport, Log);
        }
    }

    // The container releases neither the transport nor the log, because it was given both and made neither.
    private static async ValueTask ReleaseAsync(IHost? host, HostTransport transport, FailureLogCapture log)
    {
        try
        {
            if (host is not null)
            {
                await host.StopAsync();
            }
        }
        finally
        {
            host?.Dispose();
            transport.Dispose();
            log.Dispose();
        }
    }
}
