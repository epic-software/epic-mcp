using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.ContractTests.LocalCopy;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Testing;
using Epic.UnitTests;
using Epic.Workspace.Data.Sql;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Reads the two Index resources by address on a connected installation, through the MCP pipeline and against a
/// host that records every request. An address names a thing and no storage: what this PC holds is read on this PC
/// and the host is asked nothing, and only an address that this PC does not hold is read from the host.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class ConnectedIndexAddressTests : IDisposable
{
    private const string Key = "notes";
    private const string Content = "# ADR 42\n\nThe gateway times out after 45 seconds.";
    private const string NotOffered =
        "This Index operation is not available for connected indexes yet. The host that this installation is connected to does not offer it.";
    private readonly TemporaryDirectory _directory = new();

    private string Database => Path.Combine(_directory.Path, "epic.db");

    private string LocalDatabase => Path.Combine(_directory.Path, "local.db");

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// The receipt of a typed request names the document it stored on this PC. Following that address as a resource
    /// returns the document that was written and asks nothing of the host, so no identifier of the local index is
    /// sent there.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C17")]
    public async Task DocumentAddress_FromTheReceiptOfALocalRequest_IsReadOnThisPcAndAsksNothingOfTheHost(CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(cancellationToken);
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken,
            localDatabase: await LocalDatabaseAsync(cancellationToken));
        await ChangeAsync(server, "index.create_index", IndexAddress.OfWorkspace(CatalogSeed.Workspace),
            new JsonObject { ["shortKey"] = Key, ["title"] = "Own notes" }, cancellationToken);
        JsonObject receipt = await ChangeAsync(server, "index.add_document", IndexAddress.OfIndex(CatalogSeed.Workspace, Key),
            new JsonObject { ["folder"] = "Decisions", ["fileName"] = "adr-0042.md", ["content"] = Content }, cancellationToken);
        string address = receipt["effects"]![0]!["address"]!.GetValue<string>();

        // Act
        JsonElement actual = await ReadAsync(server, address, cancellationToken);

        // Assert
        await Assert.That((host.Exchanges.Count, actual.GetProperty("markdown").GetString(), actual.GetProperty("storage").GetString()))
            .IsEqualTo((0, Content, "local"));
    }

    /// <summary>
    /// An address that this PC does not hold is read from the host, also when the PC has an index with the same key:
    /// the two storages hold separate documents until something pairs them. The result names the host.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C17")]
    [EpicRequirement("REQ-C21")]
    public async Task DocumentAddress_OfADocumentThatOnlyTheHostHolds_IsReadFromTheHost(CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(cancellationToken);
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken,
            localDatabase: await LocalDatabaseAsync(cancellationToken));
        Guid workspaceId = CatalogSeed.Workspace;
        foreach (string storage in new[] { "connected", "local" })
        {
            await server.CallAsync("index_create", new { workspaceId, shortKey = Key, title = "Notes", storage }, cancellationToken);
        }

        Guid folderId = (await server.CallAsync("index_folder_create", new { workspaceId, shortKey = Key, name = "Shared", storage = "connected" },
            cancellationToken)).StructuredContent!.Value.GetProperty("id").GetGuid();
        string documentId = (await server.CallAsync("index_upload", new
        {
            uploadId = Guid.NewGuid(),
            workspaceId,
            shortKey = Key,
            folderId,
            fileName = "shared.md",
            contentText = "# Shared",
            storage = "connected"
        }, cancellationToken)).StructuredContent!.Value.GetProperty("receipt").GetProperty("documentId").GetString()!;
        int askedBefore = host.Exchanges.Count;

        // Act
        JsonElement actual = await ReadAsync(server, IndexAddress.OfDocument(workspaceId, Key, documentId), cancellationToken);

        // Assert
        await Assert.That((host.Exchanges.Count - askedBefore, actual.GetProperty("markdown").GetString(), actual.GetProperty("storage").GetString()))
            .IsEqualTo((1, "# Shared", "connected"));
    }

    /// <summary>
    /// When both storages hold what an address names, the resource returns the copy on this PC, says so and asks the
    /// host nothing. The copy on the host is read with the tool, which takes a storage.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C21")]
    public async Task DocumentAddress_ThatBothStoragesHold_IsReadOnThisPcAndTheToolReadsTheHost(CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(cancellationToken);
        // The host and this PC read one database here, so every address names something in both.
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken, localDatabase: Database);
        Guid workspaceId = CatalogSeed.Workspace;
        await ChangeAsync(server, "index.create_index", IndexAddress.OfWorkspace(workspaceId),
            new JsonObject { ["shortKey"] = Key, ["title"] = "Notes" }, cancellationToken);
        JsonObject receipt = await ChangeAsync(server, "index.add_document", IndexAddress.OfIndex(workspaceId, Key),
            new JsonObject { ["folder"] = "Decisions", ["fileName"] = "adr-0042.md", ["content"] = Content }, cancellationToken);
        string address = receipt["effects"]![0]!["address"]!.GetValue<string>();

        // Act
        JsonElement byAddress = await ReadAsync(server, address, cancellationToken);
        int askedByTheAddress = host.Exchanges.Count;
        CallToolResult onTheHost = await server.CallAsync("index_document_read",
            new { workspaceId, shortKey = Key, documentId = address.Split('/')[^1], storage = "connected" }, cancellationToken);

        // Assert
        await Assert.That((byAddress.GetProperty("storage").GetString(), askedByTheAddress)).IsEqualTo(("local", 0));
        await Assert.That((onTheHost.StructuredContent!.Value.GetProperty("storage").GetString(), host.Exchanges.Count)).IsEqualTo(("connected", 1));
    }

    /// <summary>
    /// The address of a dossier that this PC holds is read here and the host is asked nothing. For one that this PC
    /// does not hold, a host that offers no dossiers is asked only what it offers, and the caller is told that.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C06")]
    public async Task DossierAddress_OfADossierOnThisPc_IsReadOnThisPcAndAnotherIsRefusedByAHostWithoutDossiers(CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(cancellationToken);
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken,
            localDatabase: await LocalDatabaseAsync(cancellationToken));
        Guid workspaceId = CatalogSeed.Workspace;
        await server.CallAsync("index_create", new { workspaceId, shortKey = Key, title = "Notes", storage = "local" }, cancellationToken);
        var draft = new DossierDraft(Guid.NewGuid(), Guid.NewGuid(), null, "Gateway", "", "Summary", new DossierPageDraft(Guid.NewGuid(), "Main", "Body"), [], [], []);
        CallToolResult saved = await server.CallAsync("index_dossier_save", new { workspaceId, shortKey = Key, draft, storage = "local" }, cancellationToken);
        string held = $"{IndexAddress.OfIndex(workspaceId, Key)}/dossiers/{draft.DossierId:D}";
        string absent = $"{IndexAddress.OfIndex(workspaceId, Key)}/dossiers/{Guid.NewGuid():D}";

        // Act
        JsonElement actual = await ReadAsync(server, held, cancellationToken);
        int askedForTheHeldOne = host.Exchanges.Count;
        McpException refusal = (await Assert.That(() => server.Client.ReadResourceAsync(absent, cancellationToken: cancellationToken).AsTask())
            .Throws<McpException>())!;

        // Assert
        await Assert.That(saved.IsError is true).IsFalse().Because(ConnectedIndexServer.MessageOf(saved));
        await Assert.That((askedForTheHeldOne, actual.GetProperty("dossier").GetProperty("title").GetString(), actual.GetProperty("storage").GetString()))
            .IsEqualTo((0, "Gateway", "local"));
        await Assert.That(refusal.Message).Contains(NotOffered);
        await Assert.That(host.Exchanges.Count).IsEqualTo(1);
    }

    /// <summary>
    /// A draft without the place of a statement or the time a source was read is refused by the name of the missing
    /// member. Read as their defaults they would be a place and a time that nobody gave.
    /// </summary>
    /// <param name="leftOut">The member that the draft does not hold.</param>
    /// <param name="expected">What the caller is told.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C02")]
    [Arguments("offset", "'draft.mainPage.embeds[0].offset' is required.")]
    [Arguments("retrievedAt", "'draft.statements[0].sources[0].retrievedAt' is required.")]
    public async Task DossierSave_DraftWithoutAValueThatHasNoDefault_NamesTheMissingMember(string leftOut, string expected,
        CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(cancellationToken);
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken,
            localDatabase: await LocalDatabaseAsync(cancellationToken));
        Guid workspaceId = CatalogSeed.Workspace;
        await server.CallAsync("index_create", new { workspaceId, shortKey = Key, title = "Notes", storage = "local" }, cancellationToken);
        var statement = Guid.NewGuid();
        JsonNode draft = JsonSerializer.SerializeToNode(new DossierDraft(Guid.NewGuid(), Guid.NewGuid(), null, "Gateway", "", "Summary",
            new(Guid.NewGuid(), "Main", "Body", [new(statement, 4)]), [], [],
            [new(Guid.NewGuid(), statement, " claim", [new("Report", "https://epic.test/report", "Passage", DateTimeOffset.UnixEpoch)])]),
            JsonSerializerOptions.Web)!;
        draft["mainPage"]!["embeds"]![0]!.AsObject().Remove(leftOut);
        draft["statements"]![0]!["sources"]![0]!.AsObject().Remove(leftOut);

        // Act
        CallToolResult refused = await server.CallAsync("index_dossier_save", new { workspaceId, shortKey = Key, draft, storage = "local" }, cancellationToken);

        // Assert
        await Assert.That(refused.IsError).IsTrue();
        await Assert.That(ConnectedIndexServer.MessageOf(refused)).Contains(expected);
    }

    /// <summary>
    /// With the host stopped, what this PC holds is still read, because the local storage asks nothing of the host.
    /// An address that this PC does not hold is reported as unavailable: the host decides it, and no local data
    /// stands in for the answer.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C04")]
    public async Task Address_WithTheHostStopped_IsReadWhenThisPcHoldsItAndUnavailableOtherwise(CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(cancellationToken);
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken,
            localDatabase: await LocalDatabaseAsync(cancellationToken));
        await ChangeAsync(server, "index.create_index", IndexAddress.OfWorkspace(CatalogSeed.Workspace),
            new JsonObject { ["shortKey"] = Key, ["title"] = "Own notes" }, cancellationToken);
        JsonObject receipt = await ChangeAsync(server, "index.add_document", IndexAddress.OfIndex(CatalogSeed.Workspace, Key),
            new JsonObject { ["folder"] = "Decisions", ["fileName"] = "adr-0042.md", ["content"] = Content }, cancellationToken);
        string held = receipt["effects"]![0]!["address"]!.GetValue<string>();
        string absent = IndexAddress.OfDocument(CatalogSeed.Workspace, Key, "0123abcd");
        host.Stopped = true;

        // Act
        JsonElement actual = await ReadAsync(server, held, cancellationToken);
        McpException unavailable = (await Assert.That(() => server.Client.ReadResourceAsync(absent, cancellationToken: cancellationToken).AsTask())
            .Throws<McpException>())!;

        // Assert
        await Assert.That(actual.GetProperty("markdown").GetString()).IsEqualTo(Content);
        await Assert.That(unavailable.Message).Contains("The host could not be used");
    }

    /// <summary>
    /// When the local database cannot be read, Epic cannot tell whether the address names something on this PC. The
    /// read fails and the address is not sent to the host.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C17")]
    public async Task Address_WhenTheLocalDatabaseCannotBeRead_FailsWithoutAskingTheHost(CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(cancellationToken);
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken);
        string address = IndexAddress.OfDocument(CatalogSeed.Workspace, Key, "0123abcd");

        // Act
        Func<Task> read = () => server.Client.ReadResourceAsync(address, cancellationToken: cancellationToken).AsTask();

        // Assert
        await Assert.That(read).Throws<McpException>();
        await Assert.That(host.Exchanges.Count).IsEqualTo(0);
    }

    // Sends one typed request through index_change and returns its receipt.
    private static async Task<JsonObject> ChangeAsync(ConnectedIndexServer server, string type, string target, JsonObject input,
        CancellationToken cancellationToken)
    {
        CallToolResult result = await server.Client.CallToolAsync(IndexRequestDoor.ChangeTool, new Dictionary<string, object?>
        {
            ["type"] = type,
            ["version"] = 1,
            ["requestId"] = Guid.NewGuid().ToString("D"),
            ["target"] = target,
            ["input"] = JsonSerializer.SerializeToElement(input)
        }, cancellationToken: cancellationToken);
        return result.IsError is true
            ? throw new InvalidOperationException(ConnectedIndexServer.MessageOf(result))
            : IndexRequestDoor.ReceiptOf(result);
    }

    // Reads a resource and returns its JSON.
    private static async Task<JsonElement> ReadAsync(ConnectedIndexServer server, string address, CancellationToken cancellationToken)
    {
        ReadResourceResult result = await server.Client.ReadResourceAsync(address, cancellationToken: cancellationToken);
        using var document = JsonDocument.Parse(result.Contents.OfType<TextResourceContents>().Single().Text);
        return document.RootElement.Clone();
    }

    // The database of the local storage, seeded with the same workspace as the host and no index.
    /// <summary>
    /// A read of a dossier by address asks the host what it offers and then for the dossier. When somebody else signs in
    /// between the two, the second request is not sent: one read is one operation of one person.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C11")]
    public async Task DossierAddress_SomebodyElseSignsInDuringTheRead_SendsNothingMore(CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(cancellationToken);
        host.Offered = IndexContractOperations.All;
        var person = new PersonOnThisPc { SignIn = () => host.Exchanges.Count == 0 ? "first" : "second" };
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken, tokens: person,
            localDatabase: await LocalDatabaseAsync(cancellationToken));
        string address = IndexAddress.OfDossier(CatalogSeed.Workspace, Key, Guid.NewGuid());

        // Act
        McpException refused = (await Assert.That(() => server.Client.ReadResourceAsync(address, cancellationToken: cancellationToken).AsTask())
            .Throws<McpException>())!;

        // Assert
        await Assert.That(string.Join(',', host.Exchanges.Select(static exchange => exchange.Request["path"]))).IsEqualTo("/api/index/contract");
        await Assert.That(refused.Message).Contains("a new sign-in has replaced it since");
    }

    private async Task<string> LocalDatabaseAsync(CancellationToken cancellationToken)
    {
        await TestDatabase.CreateAsync(LocalDatabase, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(LocalDatabase, cancellationToken: cancellationToken);
        return LocalDatabase;
    }

    // A host that keeps its Index data in a database of its own, seeded with one workspace.
    private async Task<ReferenceIndexHost> HostAsync(CancellationToken cancellationToken)
    {
        await TestDatabase.CreateAsync(Database, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(Database, cancellationToken: cancellationToken);
        var local = new IndexTestApplication(new IndexTestStore(Database, new SqliteWorkspaceCatalogQueryService(Database)));
        return new(local.Catalogs, local.Documents, ConnectedIndex.Token);
    }
}
