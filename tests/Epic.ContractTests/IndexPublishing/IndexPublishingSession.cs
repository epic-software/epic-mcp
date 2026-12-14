using System.IO.Pipelines;
using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Index;
using Epic.Infra.Hosted.Addressing;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Modules.Index;
using Epic.Modules.Index.Composition;
using Epic.Modules.Index.Pairing;
using Epic.Requests;
using Epic.Testing;
using Epic.Workspace.Data.Sql;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.IndexPublishing;

/// <summary>
/// Serves the tools of the Index module through the real MCP pipeline over a scripted pairing, to a client whose
/// revision, capabilities and answer to a question a test chooses.
/// </summary>
/// <remarks>
/// No database and no host stands behind it: the pairing, the kept receipts and the local catalog are those of the
/// test. A composition without kept receipts is one that a test asks for by giving none.
/// </remarks>
internal sealed class IndexPublishingSession : IAsyncDisposable
{
    private readonly IHost _host;
    private readonly List<string> _questions;

    private IndexPublishingSession(IHost host, McpClient client, List<string> questions)
    {
        _host = host;
        Client = client;
        _questions = questions;
    }

    /// <summary>
    /// Gets the connected client.
    /// </summary>
    internal McpClient Client { get; }

    /// <summary>
    /// Gets the questions that the client put to its person, in order.
    /// </summary>
    internal IReadOnlyList<string> Questions
    {
        get
        {
            lock (_questions)
            {
                return [.. _questions];
            }
        }
    }

    /// <summary>
    /// Starts the server and connects a client.
    /// </summary>
    /// <param name="pairing">The pairing behind the tools. It also records when the person is asked.</param>
    /// <param name="receipts">The kept receipts, or <see langword="null"/> for a composition that has none.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <param name="answer">
    /// What the person answers a question with: accept, decline or cancel. Without one, the client declares that it
    /// cannot ask.
    /// </param>
    /// <param name="protocolVersion">The protocol revision that the client connects with.</param>
    /// <param name="apps">True for a client with MCP Apps support, which is offered the tools of the view.</param>
    /// <param name="connected">False for an installation without a host.</param>
    /// <param name="authorization">The permissions and the budget. Without them, every action is allowed and nothing is limited.</param>
    /// <param name="indexAccess">The local reachability policy. Without one, this PC holds every index.</param>
    /// <param name="connectedTo">The host that a connected installation is configured for. Without one, the host of the tests.</param>
    /// <param name="recorder">Takes the record of each request. Without one, the log of the module takes it.</param>
    /// <returns>The session; dispose it to stop the server.</returns>
    internal static async Task<IndexPublishingSession> StartAsync(ScriptedIndexPairing pairing, IIndexPublishReceipts? receipts,
        CancellationToken cancellationToken, string? answer = null, string protocolVersion = WorkspaceWire.PerRequest, bool apps = false,
        bool connected = true, ICapabilityAuthorization? authorization = null, IIndexAccess? indexAccess = null,
        HostSettings? connectedTo = null, IRequestRecorder? recorder = null)
    {
        var input = new Pipe();
        var output = new Pipe();
        HostApplicationBuilder builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        IMcpServerBuilder mcp = builder.Services.AddMcpServer().WithStreamServerTransport(input.Reader.AsStream(), output.Writer.AsStream())
            .WithToolBoundary();
        // These operations complete the local storage of the module. No tool under test calls them, so no test opens their database.
        var local = new IndexTestApplication(new IndexTestStore(NoDatabase.Path, new SqliteWorkspaceCatalogQueryService(NoDatabase.Path)));
        builder.Services.AddSingleton<IIndexDocuments>(local.Documents);
        builder.Services.AddSingleton(local.Summaries);
        builder.Services.AddSingleton<IIndexDossiers>(local.Dossiers);
        builder.Services.AddSingleton(local.Changes);
        builder.Services.AddSingleton<IIndexCatalogs>(indexAccess as IIndexCatalogs ?? local.Catalogs);
        builder.Services.AddSingleton<IIndexAccess>(indexAccess ?? new ReachableIndex());
        builder.Services.AddSingleton(authorization ?? new CapabilityAuthorization(null));
        builder.Services.AddSingleton<IIndexPairing>(pairing);
        if (receipts is not null)
        {
            builder.Services.AddSingleton(receipts);
        }

        if (recorder is not null)
        {
            builder.Services.AddSingleton(recorder);
        }

        LocalIndexModule.Create(NoDatabase.Path, connected ? connectedTo ?? ConnectedIndex.Settings : null).ConfigureMcp(mcp);
        IHost host = builder.Build();
        try
        {
            await host.StartAsync(cancellationToken);
            var questions = new List<string>();
            McpClientOptions options = ClientOptions(pairing, questions, answer, protocolVersion, apps);
            McpClient client = await McpClient.CreateAsync(new StreamClientTransport(input.Writer.AsStream(), output.Reader.AsStream()), options,
                cancellationToken: cancellationToken);
            return new(host, client, questions);
        }
        catch
        {
            host.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Calls a tool with the members of an object as its arguments.
    /// </summary>
    /// <param name="tool">The name of the tool.</param>
    /// <param name="arguments">The arguments.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The result of the tool.</returns>
    internal async Task<CallToolResult> CallAsync(string tool, object arguments, CancellationToken cancellationToken) =>
        await Client.CallToolAsync(tool,
            JsonSerializer.SerializeToElement(arguments, ModuleContract.Json).EnumerateObject()
                .ToDictionary(member => member.Name, member => (object?)member.Value),
            cancellationToken: cancellationToken);

    /// <summary>
    /// Reads what a refusal is about, as its metadata states it for a caller that acts on it.
    /// </summary>
    /// <param name="result">The result of a tool.</param>
    /// <returns>The member, or <see langword="null"/> when the refusal names none.</returns>
    internal static string? MemberOf(CallToolResult result) => result.Meta?[ToolResults.FailureKey]?["member"]?.GetValue<string>();

    /// <summary>
    /// Writes JSON in one form, so that two texts compare by their members and the order of them.
    /// </summary>
    /// <param name="json">A JSON text.</param>
    /// <returns>The same JSON without white space between its parts.</returns>
    internal static string Compact(string json) => JsonNode.Parse(json)!.ToJsonString();

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        await _host.StopAsync(CancellationToken.None);
        _host.Dispose();
    }

    private static McpClientOptions ClientOptions(ScriptedIndexPairing pairing, List<string> questions, string? answer, string protocolVersion,
        bool apps)
    {
        var options = new McpClientOptions { ProtocolVersion = protocolVersion, Capabilities = apps ? WorkspaceWire.Apps : new ClientCapabilities() };
        if (answer is not null)
        {
            options.Capabilities.Elicitation = new ElicitationCapability { Form = new() };
            options.Handlers = new McpClientHandlers
            {
                ElicitationHandler = (request, _) =>
                {
                    pairing.Record(ScriptedIndexPairing.Asked);
                    lock (questions)
                    {
                        questions.Add(request?.Message ?? "");
                    }

                    return ValueTask.FromResult(new ElicitResult { Action = answer });
                }
            };
        }

        return options;
    }
}
