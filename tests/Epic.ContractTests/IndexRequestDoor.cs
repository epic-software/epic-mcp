using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.ContractTests.ConnectedMode;
using Epic.Database.Migrations;
using Epic.Index;
using Epic.Mcp;
using Epic.Modules.Index;
using Epic.Modules.Index.Composition;
using Epic.Requests;
using Epic.Testing;
using Epic.UnitTests;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests;

/// <summary>
/// One MCP server of a kind of installation over a database of a test, as a client reaches the two tools of typed
/// requests: <c>index_read</c> for a contract and <c>index_change</c> for a request.
/// </summary>
/// <remarks>
/// Each door has its own server and its own connections to the database, so two doors over one database stand for
/// two clients of one installation.
/// </remarks>
internal sealed class IndexRequestDoor : IAsyncDisposable
{
    /// <summary>
    /// Names the tool that takes a typed request.
    /// </summary>
    internal const string ChangeTool = "index_change";

    /// <summary>
    /// Names the tool that reads a contract.
    /// </summary>
    internal const string ReadTool = "index_read";

    private readonly IAsyncDisposable _server;
    private readonly SilentHost? _host;

    private IndexRequestDoor(IAsyncDisposable server, McpClient client, FailureLogCapture log, SilentHost? host)
    {
        _server = server;
        _host = host;
        Client = client;
        Log = log;
    }

    /// <summary>
    /// Gets the client of the server.
    /// </summary>
    internal McpClient Client { get; }

    /// <summary>
    /// Gets what the server logged.
    /// </summary>
    internal FailureLogCapture Log { get; }

    /// <summary>
    /// Gets the number of requests that reached the host of a connected installation. A typed request sends none.
    /// </summary>
    internal int HostCalls => _host?.Calls ?? 0;

    /// <summary>
    /// Creates a database with one workspace.
    /// </summary>
    /// <param name="path">The path of the database file.</param>
    /// <param name="workspace">The ID of the workspace.</param>
    /// <param name="cancellationToken">Cancels the creation.</param>
    /// <returns>The application operations over the database, to prepare what a test needs to exist.</returns>
    internal static async Task<IndexTestApplication> CreateWorldAsync(string path, Guid workspace, CancellationToken cancellationToken)
    {
        await TestDatabase.CreateAsync(path, cancellationToken);
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            db.InsertWorkspace(workspace.ToString("D"), WorkspaceCatalogScope.OrganizationId.ToString("D"), "conformance", "Conformance");
        }

        return new(new IndexTestStore(path, new SqliteWorkspaceCatalogQueryService(path)));
    }

    /// <summary>
    /// Starts a server of a kind of installation over a database.
    /// </summary>
    /// <param name="kind">The kind of installation.</param>
    /// <param name="database">The path of the database on this PC.</param>
    /// <param name="authorization">The permissions and the budget of the caller.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <param name="acknowledgement">Loses the acknowledgement of a commit when armed. Standalone only.</param>
    /// <param name="module">Registers the tools in place of the Index module. Standalone only.</param>
    /// <returns>The door.</returns>
    internal static async Task<IndexRequestDoor> OpenAsync(InstallationKind kind, string database, ICapabilityAuthorization authorization,
        CancellationToken cancellationToken, LostSqliteCommitAcknowledgement? acknowledgement = null, IMcpModule? module = null)
    {
        if (kind == InstallationKind.Connected)
        {
            var host = new SilentHost();
            ConnectedIndexServer connected = await ConnectedIndexServer.StartAsync(host, cancellationToken, localDatabase: database,
                authorization: authorization);
            return new(connected, connected.Client, connected.Log, host);
        }

        var log = new FailureLogCapture();
        var local = new IndexTestApplication(new IndexTestStore(database, new SqliteWorkspaceCatalogQueryService(database), acknowledgement));
        InMemoryMcpSession session = await InMemoryMcpSession.StartAsync(module ?? LocalIndexModule.Create(NoDatabase.Path), services =>
        {
            services.AddSingleton<ILoggerProvider>(log);
            services.AddSingleton<IIndexCatalogs>(local.Catalogs);
            services.AddSingleton<IIndexAccess>(local.Catalogs);
            services.AddSingleton<IIndexDocuments>(local.Documents);
            services.AddSingleton(local.Summaries);
            services.AddSingleton<IIndexDossiers>(local.Dossiers);
            services.AddSingleton(local.Changes);
            services.AddSingleton(authorization);
        }, cancellationToken);
        return new(session, session.Client, log, host: null);
    }

    /// <summary>
    /// Reads the text of a tool result as JSON. A result of a model tool is one block of text and nothing else.
    /// </summary>
    /// <param name="result">The result of <c>index_change</c> or <c>index_read</c>.</param>
    /// <returns>The receipt, the contract or the list of request types.</returns>
    /// <exception cref="InvalidOperationException">The result has structured content or is not one block of text.</exception>
    internal static JsonObject ReceiptOf(CallToolResult result)
    {
        if (result.StructuredContent is not null || result.Content is not [TextContentBlock])
        {
            throw new InvalidOperationException("A result of a typed request must be one block of text without structured content.");
        }

        return JsonNode.Parse(((TextContentBlock)result.Content[0]).Text)!.AsObject();
    }

    /// <summary>
    /// Reads what a contract address names.
    /// </summary>
    /// <param name="address">The address of a contract or of the list of request types.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The contract or the list.</returns>
    /// <exception cref="InvalidOperationException">The tool refused the address.</exception>
    internal async Task<JsonObject> ReadAsync(string address, CancellationToken cancellationToken)
    {
        CallToolResult result = await Client.CallToolAsync(ReadTool, new Dictionary<string, object?> { ["address"] = address },
            cancellationToken: cancellationToken);
        return result.IsError is true
            ? throw new InvalidOperationException(ConnectedIndexServer.MessageOf(result))
            : ReceiptOf(result);
    }

    /// <summary>
    /// Reads the example of the contract of one version of a request type.
    /// </summary>
    /// <param name="type">The name of the request type.</param>
    /// <param name="version">The version of the contract.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A copy of the example, which a test may change.</returns>
    internal async Task<JsonObject> ExampleAsync(string type, int version, CancellationToken cancellationToken) =>
        (await ReadAsync(ContractAddress.Of(type, version), cancellationToken))["example"]!.DeepClone().AsObject();

    /// <summary>
    /// Sends one typed request.
    /// </summary>
    /// <param name="request">The request, with the members of the envelope.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The result of the tool.</returns>
    internal async Task<CallToolResult> ChangeAsync(JsonObject request, CancellationToken cancellationToken) =>
        await Client.CallToolAsync(ChangeTool,
            JsonSerializer.SerializeToElement(request).EnumerateObject().ToDictionary(member => member.Name, member => (object?)member.Value),
            cancellationToken: cancellationToken);

    /// <inheritdoc/>
    public ValueTask DisposeAsync() => _server.DisposeAsync();

    /// <summary>
    /// Stands for the host of a connected installation and counts the requests that reach it. It answers none.
    /// </summary>
    private sealed class SilentHost : HttpMessageHandler
    {
        private int _calls;

        internal int Calls => _calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            throw new HttpRequestException(HttpRequestError.ConnectionError, "A typed request must not reach the host.");
        }
    }
}
