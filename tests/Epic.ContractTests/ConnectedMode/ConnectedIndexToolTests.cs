using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.RateLimiting;
using Epic.Index;
using Epic.Infra.Hosted.Http;
using Epic.Infra.Hosted.SignIn;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Modules.Index;
using Epic.Modules.Index.Composition;
using Epic.Testing;
using Epic.UnitTests;
using Epic.Workspace.Data.Sql;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Calls the Index tools through the MCP pipeline with the module of a connected installation: for the connected
/// storage the six tools of the first slice give the results of standalone mode, the dossier tools do so on a host that
/// states dossiers (<c>ConnectedDossierToolTests</c>) and are refused on any other, the summaries are refused, for the
/// local storage every tool works on the local database and asks nothing of the host, and neither the token nor text of
/// an unusable answer reaches a result or the log. A write says where it goes: without
/// a storage it is refused, for the host it needs the sharing action and draws on the sharing budget, and every
/// result of a tool that takes a storage names the storage that answered.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class ConnectedIndexToolTests : IDisposable
{
    private const string Key = "wire";
    private const string NotAvailable =
        "This Index operation is not available for connected indexes yet. Summaries work for local indexes only.";
    private const string NotOffered =
        "This Index operation is not available for connected indexes yet. The host that this installation is connected to does not offer it.";
    private const string NotConnected =
        "This installation is not connected to a host, so it has no connected indexes. Omit storage or pass local.";
    private const string NamesNoStorage =
        "This installation keeps indexes in two places, so a write must say where it goes. Pass storage connected for the host, " +
        "where everyone who signs in reads what is stored, or storage local for the database on this PC. Nothing was stored.";
    private const string Connected = "connected";
    private const string SummaryRequest = "index_document_summary_request";
    private const string RenewedToken = "access-token-two";
    private const string HostOnlyText = "text-only-the-host-knows";
    private static readonly string[] s_slice =
        ["index_catalog", "index_sources", "index_create", "index_folder_create", "index_upload", "index_document_read"];
    private static readonly Guid s_upload = new("10000000-0000-0000-0000-000000000021");
    private static readonly Guid s_dossier = new("10000000-0000-0000-0000-000000000022");
    private static readonly Guid s_revision = new("10000000-0000-0000-0000-000000000023");
    private static readonly Guid s_page = new("10000000-0000-0000-0000-000000000024");
    private static readonly Guid s_request = new("10000000-0000-0000-0000-000000000027");
    private readonly TemporaryDirectory _directory = new();

    private string Database => Path.Combine(_directory.Path, "epic.db");

    private string LocalDatabase => Path.Combine(_directory.Path, "local.db");

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// The six tools of the first slice return, in connected mode, the payloads that are stored for standalone mode.
    /// One member differs: a result of the host names the connected storage, where a stored payload names the local one.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C02")]
    public async Task SliceTools_ConnectedToAHost_ReturnThePayloadsStoredForStandaloneMode(CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(cancellationToken);
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken);
        // The stored payloads name the local storage, which answers in standalone mode. The storage of each result is
        // checked on its own below, and then read as the stored one.
        var generated = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [Connected] = "local" };
        JsonElement Normalized(JsonElement value) => WebPayload.Normalize(value, generated);

        // Act
        CallToolResult created = await server.CallAsync("index_create",
            new { workspaceId = CatalogSeed.Workspace, shortKey = Key, title = "Wire contracts", description = "Frontend examples", storage = Connected },
            cancellationToken);
        CallToolResult folder = await server.CallAsync("index_folder_create",
            new { workspaceId = CatalogSeed.Workspace, shortKey = Key, name = "Sources", storage = Connected }, cancellationToken);
        Guid folderId = folder.StructuredContent!.Value.GetProperty("id").GetGuid();
        generated.Add(folderId.ToString("D"), "10000000-0000-0000-0000-000000000026");
        CallToolResult uploaded = await server.CallAsync("index_upload", new
        {
            uploadId = s_upload,
            workspaceId = CatalogSeed.Workspace,
            shortKey = Key,
            folderId,
            fileName = "evidence.md",
            contentBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("# Evidence")),
            title = "Evidence",
            description = (string?)null,
            storage = Connected
        }, cancellationToken);
        string documentId = uploaded.StructuredContent!.Value.GetProperty("receipt").GetProperty("documentId").GetString()!;
        generated.Add(documentId, "doc-0001");
        CallToolResult read = await server.CallAsync("index_document_read",
            new { workspaceId = CatalogSeed.Workspace, shortKey = Key, documentId }, cancellationToken);
        CallToolResult catalog = await server.CallAsync("index_catalog", new { }, cancellationToken);
        CallToolResult sources = await server.CallAsync("index_sources", new { workspaceId = CatalogSeed.Workspace, shortKey = Key }, cancellationToken);

        // Assert
        await Assert.That(string.Join(',', new[] { created, folder, uploaded, read, catalog, sources }.Select(StorageOf).Distinct())).IsEqualTo(Connected);
        await WebPayload.MatchAsync("index_create", "seeded", created, cancellationToken, Normalized);
        await WebPayload.MatchAsync("index_folder_create", "seeded", folder, cancellationToken, Normalized);
        await WebPayload.MatchAsync("index_upload", "seeded", uploaded, cancellationToken, Normalized);
        await WebPayload.MatchAsync("index_document_read", "seeded", read, cancellationToken, Normalized);
        await WebPayload.MatchAsync("index_catalog", "populated", catalog, cancellationToken, Normalized);
        await WebPayload.MatchAsync("index_sources", "seeded", sources, cancellationToken, Normalized);
    }

    /// <summary>
    /// A dossier tool is refused for a connected index when the host does not state dossiers, whether it answers what
    /// it offers or has no such answer, and whether the call names the connected storage or, for a read, leaves it out.
    /// The host is asked what it offers and nothing else, and the local database is not opened: the server of this test
    /// has none, so opening it would fail in another way.
    /// </summary>
    /// <param name="tool">The name of the tool.</param>
    /// <param name="named">Whether the call names the connected storage.</param>
    /// <param name="answersWhatItOffers">Whether the host has an answer that states what it offers.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C06")]
    [MethodDataSource(nameof(DossierCalls))]
    public async Task DossierTool_AgainstAHostThatStatesNoDossiers_IsRefusedAndOnlyAsksWhatTheHostOffers(string tool, bool named,
        bool answersWhatItOffers, CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(cancellationToken);
        host.Offered = answersWhatItOffers ? IndexContractOperations.FirstSlice : null;
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken);

        // Act
        CallToolResult result = await server.CallAsync(tool, ArgumentsOutsideTheSlice(tool, named ? Connected : null), cancellationToken);

        // Assert
        await Assert.That((ConnectedIndexServer.FailureOf(result).Kind, ConnectedIndexServer.MessageOf(result),
                string.Join(',', host.Exchanges.Select(static exchange => exchange.Request["path"]))))
            .IsEqualTo(("Validation", NotOffered, "/api/index/contract"));
        // The view stops asking for dossiers after this refusal. It goes by the name, because a host can write the words too.
        await Assert.That(result.Meta?[ToolResults.FailureKey]?["member"]?.GetValue<string>()).IsEqualTo(IIndexOffer.RefusedMember);
    }

    /// <summary>
    /// A summary of a document is refused for a connected index with the message of the connected storage, also on a host
    /// that states every operation. Nothing is asked of the host, and the local database is not opened: the server of
    /// this test has none, so opening it would fail in another way.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C06")]
    public async Task SummaryTool_ForAConnectedIndex_IsRefusedWithoutAskingTheHost(CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(cancellationToken);
        host.Offered = IndexContractOperations.All;
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken);

        // Act
        CallToolResult result = await server.CallAsync(SummaryRequest, ArgumentsOutsideTheSlice(SummaryRequest, Connected), cancellationToken);

        // Assert
        await Assert.That((ConnectedIndexServer.FailureOf(result).Kind, ConnectedIndexServer.MessageOf(result), host.Exchanges.Count))
            .IsEqualTo(("Validation", NotAvailable, 0));
    }

    /// <summary>
    /// In a connected installation a write that names no storage is refused as invalid input, also a write that the
    /// connected storage does not offer. The message says which storages to pass. Nothing is stored on this PC and
    /// nothing is asked of the host.
    /// </summary>
    /// <param name="tool">The name of the tool.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C19")]
    [MethodDataSource(nameof(ToolsThatWrite))]
    public async Task Write_ConnectedWithoutAStorage_IsRefusedAndAsksNothingOfTheHost(string tool, CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(cancellationToken);
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken,
            localDatabase: await LocalDatabaseAsync(cancellationToken));

        // Act
        CallToolResult result = await server.CallAsync(tool, WriteArguments(tool, null), cancellationToken);
        CallToolResult localCatalog = await server.CallAsync("index_catalog", new { storage = "local" }, cancellationToken);

        // Assert
        (string? kind, _, string? writeOutcome) = ConnectedIndexServer.FailureOf(result);
        await Assert.That((kind, writeOutcome, ConnectedIndexServer.MessageOf(result), host.Exchanges.Count, IndexKeys(localCatalog)))
            .IsEqualTo(("Validation", "Rejected", NamesNoStorage, 0, ""));
    }

    /// <summary>
    /// The result of a tool that takes a storage names the storage that answered: the host for a read that names none
    /// or names it, the local database for a call that names that, and the local database in an installation without
    /// a host. The text block of a result holds the same JSON as its structured content.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C21")]
    public async Task Result_OfAToolThatTakesAStorage_NamesTheStorageThatAnswered(CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(cancellationToken);
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken,
            localDatabase: await LocalDatabaseAsync(cancellationToken));
        IndexTestApplication.IndexToolCalls standalone =
            new IndexTestApplication(new IndexTestStore(LocalDatabase, new SqliteWorkspaceCatalogQueryService(LocalDatabase)))
                .Tools(new CapabilityAuthorization(null));

        // Act
        CallToolResult own = await server.CallAsync("index_catalog", new { }, cancellationToken);
        CallToolResult named = await server.CallAsync("index_catalog", new { storage = Connected }, cancellationToken);
        CallToolResult local = await server.CallAsync("index_catalog", new { storage = "local" }, cancellationToken);
        CallToolResult written = await server.CallAsync("index_create",
            new { workspaceId = CatalogSeed.Workspace, shortKey = Key, title = "Own notes", storage = "local" }, cancellationToken);
        CallToolResult alone = standalone.Call("index_catalog", new { }, cancellationToken);

        // Assert
        await Assert.That((StorageOf(own), StorageOf(named), StorageOf(local), StorageOf(written), StorageOf(alone)))
            .IsEqualTo((Connected, Connected, "local", "local", "local"));
        await Assert.That(new[] { own, local, written, alone }.All(result => JsonNode.DeepEquals(
            JsonNode.Parse(result.Content.OfType<TextContentBlock>().Single().Text), JsonNode.Parse(result.StructuredContent!.Value.GetRawText())))).IsTrue();
    }

    /// <summary>
    /// The tools of a connected installation and of a standalone one have the same names, inputs and outputs. They
    /// differ in one hint: a tool that takes a storage, and a tool that works on this PC and the host in one call,
    /// declare the open world when the installation is connected. In both modes the output of a tool that takes a
    /// storage declares the member that names the storage, and no other tool does.
    /// </summary>
    /// <param name="cancellationToken">Cancels the listings when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C02")]
    [EpicRequirement("REQ-C20")]
    [EpicRequirement("REQ-C21")]
    public async Task Tools_OfBothModes_DifferOnlyInTheOpenWorldHintOfTheToolsThatCanReachTheHost(CancellationToken cancellationToken)
    {
        // Arrange
        static string Contract(Tool tool) => tool.Name + tool.InputSchema.GetRawText() + tool.OutputSchema?.GetRawText();
        static bool TakesStorage(Tool tool) => tool.InputSchema.GetProperty("properties").TryGetProperty("storage", out _);
        static bool NamesStorage(Tool tool) => tool.OutputSchema is { } schema
            && schema.GetProperty("properties").TryGetProperty("storage", out JsonElement member)
            && member.GetProperty("enum").EnumerateArray().Select(name => name.GetString()).SequenceEqual([Connected, "local"])
            && schema.GetProperty("required").EnumerateArray().Any(name => name.GetString() == "storage");
        string[] storageTools =
        [
            .. s_slice, SummaryRequest, "index_dossier_list", "index_dossier_read", "index_dossier_activity",
            "index_dossier_page_read", "index_dossier_source_read", "index_dossier_draft_read", "index_dossier_save", "index_dossier_upload"
        ];
        string[] hostTools = [.. storageTools, "index_fetch", "index_publish_preview", "index_publish", .. ToolSurface.NeedAHost];

        // Act
        IReadOnlyList<Tool> standalone = await ToolSurface.ListAsync(LocalIndexModule.Create(NoDatabase.Path), cancellationToken: cancellationToken);
        IReadOnlyList<Tool> connected = await ToolSurface.ListAsync(LocalIndexModule.Create(NoDatabase.Path, ConnectedIndex.Settings),
            cancellationToken: cancellationToken);

        // Assert
        await Assert.That(connected.Select(Contract)).IsEquivalentTo(standalone.Select(Contract));
        await Assert.That(standalone.Where(TakesStorage).Select(tool => tool.Name)).IsEquivalentTo(storageTools);
        await Assert.That(standalone.Where(NamesStorage).Select(tool => tool.Name)).IsEquivalentTo(storageTools);
        await Assert.That(standalone.Where(tool => tool.Annotations?.OpenWorldHint != false)).IsEmpty();
        await Assert.That(connected.Where(tool => tool.Annotations?.OpenWorldHint is null)).IsEmpty();
        await Assert.That(connected.Where(tool => tool.Annotations?.OpenWorldHint == true).Select(tool => tool.Name)).IsEquivalentTo(hostTools);
    }

    /// <summary>
    /// A PC whose allow-list leaves out the sharing action writes to its local indexes only: a write for the host is
    /// forbidden and is not sent, the same write for the local storage works, and a read of the host works.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C22")]
    public async Task Write_ForTheHostWithoutTheSharingAction_IsForbiddenAndTheLocalWriteWorks(CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(cancellationToken);
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken,
            localDatabase: await LocalDatabaseAsync(cancellationToken), authorization: new CapabilityAuthorization("index.read,index.write"));
        Guid workspaceId = CatalogSeed.Workspace;

        // Act
        CallToolResult shared = await server.CallAsync("index_create", new { workspaceId, shortKey = Key, title = "Wire contracts", storage = Connected }, cancellationToken);
        int askedOfTheHost = host.Exchanges.Count;
        CallToolResult own = await server.CallAsync("index_create", new { workspaceId, shortKey = Key, title = "Own notes", storage = "local" }, cancellationToken);
        CallToolResult read = await server.CallAsync("index_catalog", new { }, cancellationToken);

        // Assert
        (string? kind, _, string? writeOutcome) = ConnectedIndexServer.FailureOf(shared);
        await Assert.That((kind, writeOutcome, askedOfTheHost, ConnectedIndexServer.FailureOf(own).Kind, ConnectedIndexServer.FailureOf(read).Kind, IndexKeys(read)))
            .IsEqualTo(("Forbidden", "Rejected", 0, null, null, ""));
    }

    /// <summary>
    /// With the sharing budget spent, a write for the host is refused as throttled with the time to wait and is not
    /// sent. A write for the local storage does not draw on that budget and still works.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C22")]
    public async Task Write_ForTheHostWithTheSharingBudgetSpent_IsThrottledAndTheLocalWriteWorks(CancellationToken cancellationToken)
    {
        // Arrange
        static TokenBucketRateLimiter Budget(int calls) => new(new TokenBucketRateLimiterOptions
        {
            TokenLimit = calls,
            TokensPerPeriod = 1,
            ReplenishmentPeriod = TimeSpan.FromHours(1),
            QueueLimit = 0,
            AutoReplenishment = false
        });
        ReferenceIndexHost host = await HostAsync(cancellationToken);
        using var authorization = new RateLimitedAuthorization(new CapabilityAuthorization(null), Budget(100), Budget(100), sharing: Budget(1));
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken,
            localDatabase: await LocalDatabaseAsync(cancellationToken), authorization: authorization);
        Guid workspaceId = CatalogSeed.Workspace;

        // Act
        CallToolResult first = await server.CallAsync("index_create", new { workspaceId, shortKey = Key, title = "Wire contracts", storage = Connected }, cancellationToken);
        int askedOfTheHost = host.Exchanges.Count;
        CallToolResult second = await server.CallAsync("index_folder_create", new { workspaceId, shortKey = Key, name = "Sources", storage = Connected }, cancellationToken);
        CallToolResult own = await server.CallAsync("index_create", new { workspaceId, shortKey = Key, title = "Own notes", storage = "local" }, cancellationToken);

        // Assert
        (string? kind, _, string? writeOutcome) = ConnectedIndexServer.FailureOf(second);
        await Assert.That((ConnectedIndexServer.FailureOf(first).Kind, kind, writeOutcome, host.Exchanges.Count - askedOfTheHost, ConnectedIndexServer.FailureOf(own).Kind))
            .IsEqualTo((null, "Throttled", "Rejected", 0, null));
        await Assert.That(ConnectedIndexServer.MessageOf(second)).StartsWith("Sharing limit reached. Nothing was stored. Wait ");
    }

    /// <summary>
    /// A tool that takes a summary request ID and no index answers from the local storage, the only one that issues
    /// such a request: an ID that the local database does not hold is not found, and nothing is asked of the host.
    /// </summary>
    /// <param name="tool">The name of the tool.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C17")]
    [MethodDataSource(nameof(ToolsKeyedByARequest))]
    public async Task ToolKeyedByARequest_Connected_AnswersFromTheLocalStorage(string tool, CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(cancellationToken);
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken,
            localDatabase: await LocalDatabaseAsync(cancellationToken));

        // Act
        CallToolResult result = await server.CallAsync(tool, ArgumentsOutsideTheSlice(tool, null), cancellationToken);

        // Assert
        await Assert.That((ConnectedIndexServer.FailureOf(result).Kind, host.Exchanges.Count)).IsEqualTo(("NotFound", 0));
    }

    /// <summary>
    /// The tests above name every Index tool that is not in the first slice. The two tools of typed requests
    /// are left out: they take no storage and act on this PC, and <see cref="IndexRequestConformanceTests"/> holds
    /// them in a connected installation. The six tools that work on both places are left out as well: they take no
    /// storage either, and the tests of the folder IndexPublishing hold them.
    /// </summary>
    /// <param name="cancellationToken">Cancels the listing when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C06")]
    public async Task ToolsOutsideTheSlice_AreAllTheIndexToolsButTheSix(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(new ScriptedHost(), cancellationToken);

        // Act
        IList<McpClientTool> tools = await server.Client.ListToolsAsync(cancellationToken: cancellationToken);

        // Assert
        await Assert.That(tools.Select(tool => tool.Name).Except(s_slice).Except(ToolSurface.TextOnly).Except(ToolSurface.NeedAHost))
            .IsEquivalentTo(DossierTools().Append(SummaryRequest).Concat(ToolsKeyedByARequest()));
    }

    /// <summary>
    /// In a connected installation a call that passes storage local works on the local database: the index, the
    /// folder, the document, a summary request and a dossier list all succeed there, and nothing is asked of the host.
    /// The same index is not on the host: the catalog without a storage, which is the host's, does not list it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C17")]
    public async Task Tools_ConnectedWithStorageLocal_WorkOnTheLocalDatabaseAndAskNothingOfTheHost(CancellationToken cancellationToken)
    {
        // Arrange
        const string Local = "local";
        ReferenceIndexHost host = await HostAsync(cancellationToken);
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken,
            localDatabase: await LocalDatabaseAsync(cancellationToken));
        Guid workspaceId = CatalogSeed.Workspace;

        // Act
        CallToolResult created = await server.CallAsync("index_create",
            new { workspaceId, shortKey = Key, title = "Own notes", storage = Local }, cancellationToken);
        CallToolResult folder = await server.CallAsync("index_folder_create",
            new { workspaceId, shortKey = Key, name = "Sources", storage = Local }, cancellationToken);
        Guid folderId = folder.StructuredContent!.Value.GetProperty("id").GetGuid();
        CallToolResult uploaded = await server.CallAsync("index_upload", new
        {
            uploadId = s_upload,
            workspaceId,
            shortKey = Key,
            folderId,
            fileName = "evidence.md",
            contentText = "# Evidence",
            storage = Local
        }, cancellationToken);
        string documentId = uploaded.StructuredContent!.Value.GetProperty("receipt").GetProperty("documentId").GetString()!;
        CallToolResult[] rest =
        [
            await server.CallAsync("index_document_read", new { workspaceId, shortKey = Key, documentId, storage = Local }, cancellationToken),
            await server.CallAsync("index_sources", new { workspaceId, shortKey = Key, storage = Local }, cancellationToken),
            await server.CallAsync("index_document_summary_request",
                new { workspaceId, shortKey = Key, documentId, suggestTitle = false, storage = Local }, cancellationToken),
            await server.CallAsync("index_dossier_list", new { workspaceId, shortKey = Key, storage = Local }, cancellationToken)
        ];
        CallToolResult localCatalog = await server.CallAsync("index_catalog", new { storage = Local }, cancellationToken);
        int askedOfTheHost = host.Exchanges.Count;
        CallToolResult hostCatalog = await server.CallAsync("index_catalog", new { }, cancellationToken);

        // Assert
        CallToolResult[] results = [created, folder, uploaded, .. rest, localCatalog, hostCatalog];
        await Assert.That(results.Select(result => ConnectedIndexServer.FailureOf(result).Kind ?? "none").Distinct()).IsEquivalentTo(["none"]);
        await Assert.That((askedOfTheHost, host.Exchanges.Count, IndexKeys(localCatalog), IndexKeys(hostCatalog)))
            .IsEqualTo((0, 1, Key, ""));
    }

    /// <summary>
    /// An installation without a host refuses a call that names the connected storage, and says what to pass instead.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C03")]
    [EpicRequirement("REQ-C17")]
    public async Task Tool_StandaloneWithStorageConnected_IsRefusedAsInvalidInput()
    {
        // Arrange
        await TestDatabase.CreateAsync(Database);
        IndexTestApplication.IndexToolCalls tools = new IndexTestApplication(new IndexTestStore(Database, new SqliteWorkspaceCatalogQueryService(Database)))
            .Tools(new CapabilityAuthorization(null));

        // Act
        CallToolResult refused = tools.Call("index_catalog", new { storage = "connected" });
        CallToolResult own = tools.Call("index_catalog", new { storage = "local" });

        // Assert
        await Assert.That((ConnectedIndexServer.FailureOf(refused).Kind, ConnectedIndexServer.MessageOf(refused), ConnectedIndexServer.FailureOf(own).Kind))
            .IsEqualTo(("Validation", NotConnected, null));
    }

    /// <summary>
    /// With the host stopped, a tool of the slice reports that the host is unavailable. A write says that nothing was stored.
    /// </summary>
    /// <param name="tool">The name of the tool.</param>
    /// <param name="writeOutcome">What the failure says about the write, if the tool writes.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C04")]
    [Arguments("index_catalog", null)]
    [Arguments("index_sources", null)]
    [Arguments("index_document_read", null)]
    [Arguments("index_create", "Rejected")]
    [Arguments("index_folder_create", "Rejected")]
    [Arguments("index_upload", "Rejected")]
    public async Task SliceTool_HostStopped_IsUnavailable(string tool, string? writeOutcome, CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(cancellationToken);
        host.Stopped = true;
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken);

        // Act
        CallToolResult result = await server.CallAsync(tool, SliceArguments(tool, writeOutcome is null ? null : Connected), cancellationToken);

        // Assert
        await Assert.That(ConnectedIndexServer.FailureOf(result)).IsEqualTo(("Unavailable", "MOD101", writeOutcome));
    }

    /// <summary>
    /// Without a sign-in, a tool of the slice is refused with the sign-in instruction and nothing is sent.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C11")]
    public async Task SliceTool_NobodySignedIn_IsRefusedWithTheSignInInstruction(CancellationToken cancellationToken)
    {
        // Arrange
        var host = new ScriptedHost();
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken, new FixedHostTokens(null));

        // Act
        CallToolResult result = await server.CallAsync("index_catalog", new { }, cancellationToken);

        // Assert
        await Assert.That((ConnectedIndexServer.FailureOf(result).Kind, host.Requests.Count)).IsEqualTo(("Forbidden", 0));
        await Assert.That(ConnectedIndexServer.MessageOf(result)).IsEqualTo("Sign-in required. Local Epic is connected to https://epic.test and has no "
            + "sign-in that the host accepts. Run this command in a terminal on this PC, then try again: " + ConnectedIndex.SignInCommand);
    }

    /// <summary>
    /// The kept sign-in cannot be read now, for example because another program has its file open. The tool says that
    /// the cause is the sign-in on this PC, so the person does not look for it at the host, and sends nothing.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C25")]
    public async Task SliceTool_KeptSignInCannotBeReadNow_SaysTheCauseIsOnThisPcAndSendsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        var host = new ScriptedHost();
        var store = new MemoryHostTokenStore
        {
            ReadFailure = new HostUnavailableException(HostUnavailableReason.KeptSignInUnavailable, new IOException("The file is in use."))
        };
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken, store: store);

        // Act
        CallToolResult result = await server.CallAsync("index_catalog", new { }, cancellationToken);

        // Assert
        await Assert.That((ConnectedIndexServer.FailureOf(result).Kind, host.Requests.Count)).IsEqualTo(("Unavailable", 0));
        await Assert.That(ConnectedIndexServer.MessageOf(result)).Contains("The sign-in kept on this PC could not be read or changed now");
    }
    /// <summary>
    /// With the token source that the program runs with: no tool works before the person signed in, and after the
    /// sign-in the tool sends the token that the authorization server issued, to the host.
    /// </summary>
    /// <param name="signedIn">Whether the person ran the sign-in first.</param>
    /// <param name="failure">The failure kind of the tool result, or "none".</param>
    /// <param name="token">The token that the host received with the call, or "none".</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C11")]
    [Arguments(false, "Forbidden", "none")]
    [Arguments(true, "none", TestAuthorizationServer.AccessToken)]
    public async Task SliceTool_WithTheKeptSignIn_WorksOnlyAfterThePersonSignedIn(bool signedIn, string failure, string token,
        CancellationToken cancellationToken)
    {
        // Arrange
        using var network = new TestAuthorizationServer();
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(network, cancellationToken, store: new MemoryHostTokenStore());
        if (signedIn)
        {
            await server.Services.GetRequiredService<HostSignIn>()
                .SignInAsync(LocalIndexModule.HostSignInPath, network.Browser(), TimeSpan.FromSeconds(20), cancellationToken);
        }

        network.Requests.Clear();

        // Act
        CallToolResult result = await server.CallAsync("index_catalog", new { }, cancellationToken);

        // Assert
        await Assert.That((ConnectedIndexServer.FailureOf(result).Kind ?? "none",
                network.Requests.Where(request => request.Address == TestAuthorizationServer.CatalogAddress).Select(request => request.Token).SingleOrDefault() ?? "none"))
            .IsEqualTo((failure, token));
    }

    /// <summary>
    /// Neither the first token nor a renewed one appears in a tool result or in the log, over calls that succeed, are
    /// refused, lose their answer, fail at the host, are redirected and are answered with a document that holds the token.
    /// Every answer is taken by the call it is meant for: local Epic repeats a read after 502, 503 and 504, and not after 500.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C08")]
    public async Task Tools_OverSuccessesAndFailures_PutNoTokenInAResultOrTheLog(CancellationToken cancellationToken)
    {
        // Arrange
        const string Sources = """{"folders":[],"documents":[]}""";
        ScriptedHost host = new ScriptedHost()
            .Answer(200, Sources)
            .Answer(401).Answer(200, Sources)
            .Fail(new IOException("The connection was closed."))
            .Answer(500, """{"message":"The request failed.","traceId":"0af7651916cd43dd8448eb211c80319c","writeOutcome":null}""")
            .Answer((_, _) =>
            {
                HttpResponseMessage redirect = ScriptedHost.Response(302, null, "application/json");
                redirect.Headers.Location = new("https://other.test/api/index/catalog");
                return Task.FromResult(redirect);
            })
            .Answer(200, $"See {ConnectedIndex.Token}.", "text/markdown; charset=utf-8");
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken,
            new FixedHostTokens(ConnectedIndex.Token, RenewedToken));
        object scope = new { workspaceId = CatalogSeed.Workspace, shortKey = Key };
        object document = new { workspaceId = CatalogSeed.Workspace, shortKey = Key, documentId = "0123abcd" };

        // Act
        CallToolResult[] results =
        [
            await server.CallAsync("index_sources", scope, cancellationToken),
            await server.CallAsync("index_sources", scope, cancellationToken),
            await server.CallAsync("index_upload", new
            {
                uploadId = s_upload, workspaceId = CatalogSeed.Workspace, shortKey = Key, folderId = s_page, fileName = "evidence.md", contentText = "# Evidence",
                storage = Connected
            }, cancellationToken),
            await server.CallAsync("index_catalog", new { }, cancellationToken),
            await server.CallAsync("index_document_read", document, cancellationToken),
            await server.CallAsync("index_document_read", document, cancellationToken)
        ];

        // Assert
        string everything = string.Join('\n', results.Select(result => JsonSerializer.Serialize(result, ModuleContract.Json)))
            + string.Join('\n', server.Log.Entries.Select(Text));
        await Assert.That((host.Requests.Count, host.AnswersLeft)).IsEqualTo((7, 0));
        await Assert.That(host.Requests.Select(request => request.Token ?? "").Distinct()).IsEquivalentTo([ConnectedIndex.Token, RenewedToken]);
        await Assert.That(results.Select(result => ConnectedIndexServer.FailureOf(result).Kind ?? "none"))
            .IsEquivalentTo(["none", "none", "OutcomeUnknown", "Unavailable", "Unavailable", "Unavailable"], CollectionOrdering.Matching);
        await Assert.That(everything).Contains("The host answered with a redirect, which local Epic does not follow.");
        await Assert.That(everything).DoesNotContain(ConnectedIndex.Token).And.DoesNotContain(RenewedToken);
    }

    /// <summary>
    /// An answer of the wrong form or above the size limit is reported as unavailable. The log names the reason and
    /// holds no text of the answer.
    /// </summary>
    /// <param name="oversized">Whether the answer is too large instead of misshapen.</param>
    /// <param name="reason">A fragment of the logged reason.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C15")]
    [Arguments(false, "does not have the form of IndexCatalog")]
    [Arguments(true, "larger than local Epic accepts")]
    public async Task Catalog_UnusableAnswer_IsUnavailableWithALoggedReasonAndNoTextOfTheAnswer(bool oversized, string reason,
        CancellationToken cancellationToken)
    {
        // Arrange
        string body = oversized
            ? $$"""{"workspaces":[],"indexes":[],"padding":"{{HostOnlyText}}{{new string('x', 11 * 1024 * 1024)}}"}"""
            : $$"""{"workspaces":"{{HostOnlyText}}","indexes":[]}""";
        ScriptedHost host = new ScriptedHost().Answer(200, body);
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken);

        // Act
        CallToolResult result = await server.CallAsync("index_catalog", new { }, cancellationToken);

        // Assert
        string log = string.Join('\n', server.Log.Entries.Where(entry => entry.Category == "Epic.Tools").Select(Text));
        await Assert.That(ConnectedIndexServer.FailureOf(result)).IsEqualTo(("Unavailable", "MOD101", null));
        await Assert.That(log).Contains(reason).And.DoesNotContain(HostOnlyText);
        await Assert.That(JsonSerializer.Serialize(result, ModuleContract.Json)).DoesNotContain(HostOnlyText);
    }

    /// <summary>
    /// Every installation registers the local store, because every installation offers the local indexes. Only a
    /// connected one registers anything of a host, so an installation without the setting composes what it did before.
    /// </summary>
    /// <param name="connected">Whether the module is composed for a connected installation.</param>
    [Test]
    [EpicRequirement("REQ-C03")]
    [EpicRequirement("REQ-C17")]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ConfigureServices_ForAnInstallation_RegistersTheHostOnlyWhenConnected(bool connected)
    {
        // Arrange
        var services = new ServiceCollection();
        IndexModule module = LocalIndexModule.Create(NoDatabase.Path, connected ? ConnectedIndex.Settings : null);

        // Act
        module.ConfigureServices(services);

        // Assert
        string[] assemblies = [.. services
            .SelectMany(service => new[]
                {
                    service.ServiceType,
                    service.IsKeyedService ? service.KeyedImplementationType : service.ImplementationType,
                    (service.IsKeyedService ? service.KeyedImplementationInstance : service.ImplementationInstance)?.GetType()
                }
                .Concat(service.ServiceType.GenericTypeArguments))
            .OfType<Type>().Select(type => type.Assembly.GetName().Name!).Distinct()];
        await Assert.That(assemblies).Contains("Epic.Index.Data.Sql");
        await Assert.That((assemblies.Contains("Epic.Index.Data.Remote"), assemblies.Contains("Epic.Infra.Hosted"),
                services.Any(service => service.IsKeyedService && Equals(service.ServiceKey, IndexStorage.Connected))))
            .IsEqualTo((connected, connected, connected));
    }

    /// <summary>
    /// Lists the Index tools that work on dossiers, which the connected storage offers when its host states them.
    /// </summary>
    /// <returns>The names of the tools.</returns>
    public static IEnumerable<string> DossierTools() =>
    [
        "index_dossier_list", "index_dossier_read", "index_dossier_page_read", "index_dossier_source_read", "index_dossier_draft_read",
        "index_dossier_save", "index_dossier_upload", "index_dossier_activity"
    ];

    /// <summary>
    /// Lists the Index tools that take a summary request ID and no index.
    /// </summary>
    /// <returns>The names of the tools.</returns>
    public static IEnumerable<string> ToolsKeyedByARequest() =>
        ["index_document_summary_read", "index_document_summary_save", "index_document_summary_status"];

    /// <summary>
    /// Lists the Index tools that write and take a storage: three of the first slice, the summary request and two that
    /// work on dossiers.
    /// </summary>
    /// <returns>The names of the tools.</returns>
    public static IEnumerable<string> ToolsThatWrite() =>
        ["index_create", "index_folder_create", "index_upload", "index_document_summary_request", "index_dossier_save", "index_dossier_upload"];

    /// <summary>
    /// Lists each dossier tool naming the connected storage and, for a read, once more leaving the storage out, each
    /// against a host that answers what it offers and one that does not. A write that leaves the storage out is refused
    /// before its storage is chosen.
    /// </summary>
    /// <returns>The name of the tool, whether the call names the storage and whether the host answers what it offers.</returns>
    public static IEnumerable<(string Tool, bool Named, bool AnswersWhatItOffers)> DossierCalls() =>
        from tool in DossierTools()
        from named in ToolsThatWrite().Contains(tool) ? new[] { true } : [true, false]
        from answers in new[] { true, false }
        select (tool, named, answers);

    private static Dictionary<string, object?> WriteArguments(string tool, string? storage) =>
        s_slice.Contains(tool) ? SliceArguments(tool, storage) : ArgumentsOutsideTheSlice(tool, storage);

    private static Dictionary<string, object?> SliceArguments(string tool, string? storage)
    {
        Guid workspaceId = CatalogSeed.Workspace;
        object arguments = tool switch
        {
            "index_catalog" => new { },
            "index_sources" => new { workspaceId, shortKey = Key },
            "index_document_read" => new { workspaceId, shortKey = Key, documentId = "0123abcd" },
            "index_create" => new { workspaceId, shortKey = Key, title = "Wire contracts" },
            "index_folder_create" => new { workspaceId, shortKey = Key, name = "Sources" },
            "index_upload" => new { uploadId = s_upload, workspaceId, shortKey = Key, folderId = s_page, fileName = "evidence.md", contentText = "# Evidence" },
            _ => throw new InvalidOperationException($"No arguments are known for {tool}.")
        };
        return Members(arguments, storage);
    }

    private static Dictionary<string, object?> ArgumentsOutsideTheSlice(string tool, string? storage)
    {
        Guid workspaceId = CatalogSeed.Workspace;
        object arguments = tool switch
        {
            SummaryRequest => new { workspaceId, shortKey = Key, documentId = "0123abcd", suggestTitle = true },
            "index_document_summary_read" or "index_document_summary_status" => new { requestId = s_request },
            "index_document_summary_save" => new { requestId = s_request, sentences = new[] { "Evidence for the claim." }, suggestedTitle = "Evidence" },
            "index_dossier_list" => new { workspaceId, shortKey = Key },
            "index_dossier_read" or "index_dossier_draft_read" or "index_dossier_activity" => new { workspaceId, shortKey = Key, dossierId = s_dossier },
            "index_dossier_page_read" => new { workspaceId, shortKey = Key, dossierId = s_dossier, revisionId = s_revision, pageId = s_page },
            "index_dossier_source_read" => new { workspaceId, shortKey = Key, dossierId = s_dossier, revisionId = s_revision, documentId = "0123abcd" },
            "index_dossier_save" => new { workspaceId, shortKey = Key, draft = Draft() },
            "index_dossier_upload" => new
            {
                workspaceId,
                shortKey = Key,
                dossierId = s_dossier,
                uploadRevisionId = s_revision,
                fileName = "Notes.md",
                contentText = "# Notes\n"
            },
            _ => throw new InvalidOperationException($"No arguments are known for {tool}.")
        };
        return Members(arguments, storage);
    }

    // The members of an object as tool arguments, with the storage when the call names one.
    private static Dictionary<string, object?> Members(object arguments, string? storage)
    {
        var members = JsonSerializer.SerializeToElement(arguments, ModuleContract.Json).EnumerateObject()
            .ToDictionary(member => member.Name, member => (object?)member.Value);
        if (storage is not null)
        {
            members.Add("storage", storage);
        }

        return members;
    }

    // The storage that a result names, or null when it names none.
    private static string? StorageOf(CallToolResult result) =>
        result.StructuredContent is { } content && content.TryGetProperty("storage", out JsonElement storage) ? storage.GetString() : null;

    // The short keys of the indexes that a catalog result lists, joined in the order of the result.
    private static string IndexKeys(CallToolResult catalog) =>
        string.Join(',', catalog.StructuredContent!.Value.GetProperty("indexes").EnumerateArray().Select(index => index.GetProperty("shortKey").GetString()));

    // A main page that embeds one statement citing a document, and one subpage.
    private static DossierDraft Draft()
    {
        var statementRevision = new Guid("10000000-0000-0000-0000-000000000031");
        return new DossierDraft(s_dossier, s_revision, null, "Dossier", "", "Summary",
            new DossierPageDraft(s_page, "Main", "Main body", [new DossierEmbedDraft(statementRevision, 4)]),
            [new DossierLinkDraft(new DossierPageDraft(new Guid("10000000-0000-0000-0000-000000000032"), "Details", "Subpage body"), "For details.")],
            ["0123abcd"],
            [new DossierStatementDraft(new Guid("10000000-0000-0000-0000-000000000033"), statementRevision, "Claim",
                [new SourceReferenceDraft("Evidence", "Evidence.md", "An exact passage.", new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), DocumentId: "0123abcd")])]);
    }

    private static string Text(FailureLogCapture.Entry entry) =>
        $"{entry.Category} {entry.Message} {entry.Cause} {string.Join(' ', entry.Scope.Select(field => $"{field.Key}={field.Value}"))}";

    // The database of the local storage, seeded with the same workspace as the host and no index.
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
        return new(local.Catalogs, local.Documents, ConnectedIndex.Token, local.Dossiers);
    }
}
