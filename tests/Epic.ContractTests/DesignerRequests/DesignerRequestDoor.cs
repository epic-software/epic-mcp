using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.ContractTests.DesignerReading;
using Epic.Database.Migrations;
using Epic.Designer;
using Epic.Designer.Data.Sql;
using Epic.Mcp;
using Epic.Modules.Designer;
using Epic.Modules.Designer.Composition;
using Epic.Requests;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using WorkspaceModel = Epic.Workspace.Domain.Workspace;

namespace Epic.ContractTests.DesignerRequests;

/// <summary>
/// One MCP server of the Designer module of a kind of installation over a migrated database with one workspace, as a
/// client reaches the tools <c>designer_catalog</c>, <c>designer_read</c> and <c>designer_change</c>.
/// </summary>
/// <remarks>
/// A standalone installation is composed as a PC composes it. A connected and a shared installation are composed on
/// the same SQLite storage, declared as that kind and without the provider ports.
/// </remarks>
internal sealed class DesignerRequestDoor : IAsyncDisposable
{
    /// <summary>
    /// Names the tool that takes a typed request.
    /// </summary>
    internal const string ChangeTool = "designer_change";

    /// <summary>
    /// Names the tool that reads by address.
    /// </summary>
    internal const string ReadTool = "designer_read";

    /// <summary>
    /// The workspace of every request.
    /// </summary>
    internal static readonly Guid Workspace = new("70000000-0000-0000-0000-000000000001");

    private readonly TemporaryDirectory _directory;
    private readonly InMemoryMcpSession _session;

    private DesignerRequestDoor(TemporaryDirectory directory, InMemoryMcpSession session)
    {
        _directory = directory;
        _session = session;
    }

    /// <summary>
    /// Gets the client of the server.
    /// </summary>
    internal McpClient Client => _session.Client;

    private string Database => Path.Combine(_directory.Path, "designer.db");

    /// <summary>
    /// Creates the database and the workspace, and starts a server of a kind of installation over them.
    /// </summary>
    /// <param name="kind">The kind of installation.</param>
    /// <param name="authorization">The permissions and the budget of the caller.</param>
    /// <param name="cancellationToken">Cancels the start.</param>
    /// <returns>The door.</returns>
    internal static async Task<DesignerRequestDoor> OpenAsync(InstallationKind kind, ICapabilityAuthorization authorization,
        CancellationToken cancellationToken)
    {
        var directory = new TemporaryDirectory();
        try
        {
            string file = Path.Combine(directory.Path, "designer.db");
            await EpicDatabaseMigrator.ApplyAsync(file, cancellationToken);
            await DesignerPersistence.VerifySchemaAsync(file, null, cancellationToken);
            RegisterWorkspace(file, cancellationToken);
            DesignerModule module = kind == InstallationKind.Standalone ? LocalDesignerModule.Create(file) : new DesignerModule(new DesignerKindStorage(file, kind));
            InMemoryMcpSession session = await InMemoryMcpSession.StartAsync(module, services =>
            {
                services.AddWorkspacePersistence(file, WorkspaceAccess.Only(Workspace));
                services.AddSingleton<IHostedGitSourceReader, UnreachedGitSource>();
                module.ConfigureServices(services);
                services.AddSingleton(authorization);
            }, cancellationToken);
            return new(directory, session);
        }
        catch
        {
            directory.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Reads the text of a result of <c>designer_change</c> as JSON.
    /// </summary>
    /// <param name="result">The result.</param>
    /// <returns>The receipt.</returns>
    /// <exception cref="InvalidOperationException">The result has structured content or is not one block of text.</exception>
    internal static JsonObject ReceiptOf(CallToolResult result) =>
        result.StructuredContent is null && result.Content is [TextContentBlock text]
            ? JsonNode.Parse(text.Text)!.AsObject()
            : throw new InvalidOperationException("A result of a typed request must be one block of text without structured content.");

    /// <summary>
    /// Opens the workspace with <c>designer_catalog</c>.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The catalogue.</returns>
    internal Task<JsonObject> CatalogAsync(CancellationToken cancellationToken) =>
        CallAsync("designer_catalog", new Dictionary<string, object?> { ["workspaceId"] = Workspace }, cancellationToken);

    /// <summary>
    /// Reads what an address names with <c>designer_read</c>.
    /// </summary>
    /// <param name="address">The address.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The structured result.</returns>
    /// <exception cref="InvalidOperationException">The tool refused the address.</exception>
    internal Task<JsonObject> ReadAsync(string address, CancellationToken cancellationToken) =>
        CallAsync(ReadTool, new Dictionary<string, object?> { ["address"] = address }, cancellationToken);

    /// <summary>
    /// Reads the example of the contract of one version of a request type.
    /// </summary>
    /// <param name="type">The name of the request type.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>A copy of the example of version 1, which a test may change.</returns>
    internal async Task<JsonObject> ExampleAsync(string type, CancellationToken cancellationToken) =>
        (await ReadAsync(ContractAddress.Of(type, 1), cancellationToken))["example"]!.DeepClone().AsObject();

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

    /// <summary>
    /// Sends one typed request that must be applied.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The receipt.</returns>
    /// <exception cref="InvalidOperationException">The request was refused.</exception>
    internal async Task<JsonObject> ApplyAsync(JsonObject request, CancellationToken cancellationToken)
    {
        CallToolResult result = await ChangeAsync(request, cancellationToken);
        JsonObject receipt = ReceiptOf(result);
        return result.IsError is true ? throw new InvalidOperationException(receipt.ToJsonString()) : receipt;
    }

    /// <summary>
    /// Reads the rows of the table of requests on a connection of its own.
    /// </summary>
    /// <returns>Type, target, door and asker of every row, in the order of their request IDs.</returns>
    internal (string Type, string Target, string Door, string? Asker)[] Rows()
    {
        using var connection = new SqliteConnection($"Data Source={Database};Pooling=False");
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT Type, Target, Door, Asker FROM Requests ORDER BY RequestId";
        using SqliteDataReader reader = command.ExecuteReader();
        var rows = new List<(string, string, string, string?)>();
        while (reader.Read())
        {
            rows.Add((reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.IsDBNull(3) ? null : reader.GetString(3)));
        }

        return [.. rows];
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await _session.DisposeAsync();
        SqliteConnection.ClearAllPools();
        _directory.Dispose();
    }

    private async Task<JsonObject> CallAsync(string tool, Dictionary<string, object?> arguments, CancellationToken cancellationToken)
    {
        CallToolResult result = await Client.CallToolAsync(tool, arguments, cancellationToken: cancellationToken);
        return result.IsError is true || result.StructuredContent is not { } content
            ? throw new InvalidOperationException(string.Join(" ", result.Content.OfType<TextContentBlock>().Select(block => block.Text)))
            : JsonNode.Parse(content.GetRawText())!.AsObject();
    }

    private static void RegisterWorkspace(string file, CancellationToken cancellationToken)
    {
        var registrations = new ServiceCollection();
        registrations.AddWorkspacePersistence(file, WorkspaceAccess.Only(Workspace));
        using ServiceProvider provider = registrations.BuildServiceProvider();
        var workspace = new WorkspaceModel(Workspace, WorkspaceCatalogScope.OrganizationId, "designer-requests", "Designer requests");
        if (!provider.GetRequiredService<IWorkspaceRegistrationStorageService>()
            .TryRegister(workspace, new Dictionary<Guid, (string Path, string? ShortName)>(), cancellationToken))
        {
            throw new InvalidOperationException("The door could not register its workspace.");
        }
    }
}
