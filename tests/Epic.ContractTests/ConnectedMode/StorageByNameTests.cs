using System.Text.Json;
using Epic.Mcp;
using Epic.Testing;
using Epic.Workspace.Data.Sql;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Calls the Index tools through the MCP pipeline of a connected installation, with a host that records every request
/// it gets: a call names its storage with one of the two names, or names none. A number, a number as text and a list
/// of names are refused before the tool runs, although the converter of the argument reads each of them as a storage.
/// So a client that fills in the first value of an enumeration shares nothing with the host.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class StorageByNameTests : IDisposable
{
    private const string Key = "named";
    private const string NamesNoStorage =
        "This installation keeps indexes in two places, so a write must say where it goes. Pass storage connected for the host, " +
        "where everyone who signs in reads what is stored, or storage local for the database on this PC. Nothing was stored.";
    private const string NotAName = "'storage' must be one of: connected, local.";
    private const string NotText = "'storage' must be a string; got a number.";
    private readonly TemporaryDirectory _directory = new();

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// A write whose storage is a number, a number as text, a list of names or a name in another letter case is
    /// rejected with what to pass. Nothing is asked of the host and nothing is stored on this PC, also where the
    /// converter would read the local storage.
    /// </summary>
    /// <param name="storage">The storage argument as JSON.</param>
    /// <param name="problem">The sentence that says what the argument must be.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C19")]
    [Arguments("0", NotText)]
    [Arguments("1", NotText)]
    [Arguments("\"0\"", NotAName)]
    [Arguments("\"1\"", NotAName)]
    [Arguments("\" 0 \"", NotAName)]
    [Arguments("\" 1 \"", NotAName)]
    [Arguments("\"connected, local\"", NotAName)]
    [Arguments("\"local,connected\"", NotAName)]
    [Arguments("\"Connected\"", NotAName)]
    [Arguments("\"LOCAL\"", NotAName)]
    public async Task Write_WhoseStorageIsNotAName_IsRejectedAndNothingIsSentOrStored(string storage, string problem,
        CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(cancellationToken);
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken,
            localDatabase: await LocalDatabaseAsync(cancellationToken));

        // Act
        CallToolResult result = await CreateAsync(server, storage, cancellationToken);
        int askedOfTheHost = host.Exchanges.Count;
        CallToolResult localCatalog = await server.CallAsync("index_catalog", new { storage = "local" }, cancellationToken);

        // Assert
        (string? kind, string? code, _) = ConnectedIndexServer.FailureOf(result);
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(ConnectedIndexServer.MessageOf(result))
            .IsEqualTo($"Invalid arguments for 'index_create'. {problem} Correct the arguments and call the tool again.");
        await Assert.That((kind, code, ToolResults.WriteOutcomeOf(result))).IsEqualTo(("Validation", "MOD103", WriteOutcome.Rejected));
        await Assert.That(askedOfTheHost).IsEqualTo(0);
        await Assert.That(IndexKeys(localCatalog)).IsEqualTo("");
    }

    /// <summary>
    /// A read whose storage is a number is rejected in the same way, and nothing is asked of the host.
    /// </summary>
    /// <param name="storage">The storage argument as JSON.</param>
    /// <param name="problem">The sentence that says what the argument must be.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C17")]
    [Arguments("0", NotText)]
    [Arguments("\"0\"", NotAName)]
    public async Task Read_WhoseStorageIsNotAName_IsRejectedAndNothingIsAsked(string storage, string problem, CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(cancellationToken);
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken);

        // Act
        CallToolResult result = await server.Client.CallToolAsync("index_catalog",
            new Dictionary<string, object?> { ["storage"] = Json(storage) }, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(ConnectedIndexServer.MessageOf(result))
            .IsEqualTo($"Invalid arguments for 'index_catalog'. {problem} Correct the arguments and call the tool again.");
        await Assert.That((ToolResults.WriteOutcomeOf(result), host.Exchanges.Count)).IsEqualTo((WriteOutcome.Rejected, 0));
    }

    /// <summary>
    /// A write that names the host is sent to the host, and one that names this PC is stored here and asks nothing of
    /// the host.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C17")]
    public async Task Write_ThatNamesItsStorage_ReachesThatStorageAndNoOther(CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(cancellationToken);
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken,
            localDatabase: await LocalDatabaseAsync(cancellationToken));

        // Act
        CallToolResult shared = await CreateAsync(server, "\"connected\"", cancellationToken);
        string[] sent = [.. host.Exchanges.Select(exchange => exchange.Request["method"]!.GetValue<string>())];
        CallToolResult own = await CreateAsync(server, "\"local\"", cancellationToken);
        int askedForTheLocalWrite = host.Exchanges.Count - sent.Length;
        CallToolResult localCatalog = await server.CallAsync("index_catalog", new { storage = "local" }, cancellationToken);

        // Assert
        await Assert.That(shared.IsError is true).IsFalse().Because(ConnectedIndexServer.MessageOf(shared));
        await Assert.That(own.IsError is true).IsFalse().Because(ConnectedIndexServer.MessageOf(own));
        await Assert.That(sent).IsEquivalentTo(new[] { "POST" });
        await Assert.That((StorageOf(shared), StorageOf(own), askedForTheLocalWrite, IndexKeys(localCatalog)))
            .IsEqualTo(("connected", "local", 0, Key));
    }

    /// <summary>
    /// A write that names no storage, by leaving the argument out or by passing null, is refused by the tool as
    /// before, with the two storages to pass. Nothing is asked of the host.
    /// </summary>
    /// <param name="omitted">Whether the call leaves the argument out; otherwise it passes null.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C19")]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Write_ThatNamesNoStorage_IsRefusedByTheToolAsBefore(bool omitted, CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(cancellationToken);
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken,
            localDatabase: await LocalDatabaseAsync(cancellationToken));

        // Act
        CallToolResult result = await CreateAsync(server, omitted ? null : "null", cancellationToken);

        // Assert
        (string? kind, _, string? writeOutcome) = ConnectedIndexServer.FailureOf(result);
        await Assert.That((kind, writeOutcome, ConnectedIndexServer.MessageOf(result), host.Exchanges.Count))
            .IsEqualTo(("Validation", "Rejected", NamesNoStorage, 0));
    }

    /// <summary>
    /// A name with spaces around it is still that name, so the write reaches the storage it names.
    /// </summary>
    /// <param name="storage">The storage argument as JSON.</param>
    /// <param name="reached">The storage that the result names.</param>
    /// <param name="sent">The number of requests that the host gets.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C17")]
    [Arguments("\" connected \"", "connected", 1)]
    [Arguments("\" local \"", "local", 0)]
    public async Task Write_ThatPutsSpacesAroundTheName_ReachesTheStorageItNames(string storage, string reached, int sent,
        CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(cancellationToken);
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken,
            localDatabase: await LocalDatabaseAsync(cancellationToken));

        // Act
        CallToolResult result = await CreateAsync(server, storage, cancellationToken);

        // Assert
        await Assert.That(result.IsError is true).IsFalse().Because(ConnectedIndexServer.MessageOf(result));
        await Assert.That((StorageOf(result), host.Exchanges.Count)).IsEqualTo((reached, sent));
    }

    // Creates an index with the storage argument as the JSON says, or without the argument for null.
    private static async Task<CallToolResult> CreateAsync(ConnectedIndexServer server, string? storage, CancellationToken cancellationToken)
    {
        var arguments = new Dictionary<string, object?>
        {
            ["workspaceId"] = CatalogSeed.Workspace,
            ["shortKey"] = Key,
            ["title"] = "Named storage"
        };
        if (storage is not null)
        {
            arguments.Add("storage", Json(storage));
        }

        return await server.Client.CallToolAsync("index_create", arguments, cancellationToken: cancellationToken);
    }

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    // The storage that a result names, or null when it names none.
    private static string? StorageOf(CallToolResult result) =>
        result.StructuredContent is { } content && content.TryGetProperty("storage", out JsonElement storage) ? storage.GetString() : null;

    // The short keys of the indexes that a catalog result lists, joined in the order of the result.
    private static string IndexKeys(CallToolResult catalog) =>
        string.Join(',', catalog.StructuredContent!.Value.GetProperty("indexes").EnumerateArray().Select(index => index.GetProperty("shortKey").GetString()));

    // The database of the local storage, seeded with the same workspace as the host and no index.
    private async Task<string> LocalDatabaseAsync(CancellationToken cancellationToken)
    {
        string path = Path.Combine(_directory.Path, "local.db");
        await TestDatabase.CreateAsync(path, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(path, cancellationToken: cancellationToken);
        return path;
    }

    // A host that keeps its Index data in a database of its own, seeded with one workspace.
    private async Task<ReferenceIndexHost> HostAsync(CancellationToken cancellationToken)
    {
        string path = Path.Combine(_directory.Path, "epic.db");
        await TestDatabase.CreateAsync(path, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(path, cancellationToken: cancellationToken);
        var local = new IndexTestApplication(new IndexTestStore(path, new SqliteWorkspaceCatalogQueryService(path)));
        return new(local.Catalogs, local.Documents, ConnectedIndex.Token);
    }
}
