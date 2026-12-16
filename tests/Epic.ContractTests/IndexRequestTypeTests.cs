using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Index;
using Epic.Index.Data.Sql;
using Epic.Index.Requests;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Modules.Index;
using Epic.Modules.Index.Composition;
using Epic.Modules.Index.Requests;
using Epic.Requests;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests;

/// <summary>
/// Verifies what the two request types of Index do on their own, beyond the rules that
/// <see cref="IndexRequestConformanceTests"/> holds every request type to: <c>index.add_document</c> makes a missing
/// folder in the commit that stores the document, and each refusal of the store names its code, its retry class and
/// what it settled.
/// </summary>
/// <remarks>
/// Each test sends its request through the tool <c>index_change</c> of a standalone installation, as a client calls
/// it, and reads the result back through the application operations that the other doors use.
/// </remarks>
[Property("Boundary", "Contract")]
[Property("Requirement", "request-pipeline")]
public sealed class IndexRequestTypeTests : IDisposable
{
    private const string Index = "arch";
    private const string Content = "# ADR 42\n\nThe gateway times out after 45 seconds.";
    private static readonly Guid s_workspace = new("9a8d0e88-16d9-4a3c-8d7a-5bd6ff26b902");
    private readonly TemporaryDirectory _directory = new();

    private string Database => Path.Combine(_directory.Path, "epic.db");

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// A shared host offers neither request type of Index yet, so the registry of Index for that kind is empty.
    /// </summary>
    [Test]
    public async Task IndexTypes_OnASharedHost_AreNotOffered()
    {
        // Arrange

        // Act
        RequestRegistry<IndexRequestOperations> shared = IndexRequestCatalog.Create(InstallationKind.Shared);

        // Assert
        await Assert.That(new CreateIndexRequest().ActionsIn(InstallationKind.Shared)).IsNull();
        await Assert.That(new AddDocumentRequest().ActionsIn(InstallationKind.Shared)).IsNull();
        await Assert.That(shared.Requests).IsEmpty();
        await Assert.That(shared.TypeNames).IsEmpty();
    }

    /// <summary>
    /// A document for a folder that the index does not have is stored with that folder, and the receipt names the
    /// document and says that the folder is new.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task AddDocument_ForAFolderThatIsMissing_MakesTheFolderWithTheDocument(CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication application = await WorldAsync(withIndex: true, cancellationToken);
        await using IndexRequestDoor door = await OpenAsync(cancellationToken);

        // Act
        JsonObject receipt = IndexRequestDoor.ReceiptOf(await door.ChangeAsync(AddDocument(Guid.NewGuid()), cancellationToken));

        // Assert
        IndexSources sources = await application.Catalogs.SourcesAsync(s_workspace, Index, cancellationToken);
        await Assert.That(receipt["outcome"]!.GetValue<string>()).IsEqualTo("applied").Because(receipt.ToJsonString());
        await Assert.That(sources.Folders.Select(folder => folder.Name)).IsEquivalentTo(new[] { "Decisions" });
        IndexDocument document = sources.Documents.Single();
        await Assert.That((document.FolderId, document.OriginalFileName, document.Title)).IsEqualTo((sources.Folders[0].Id, "adr-0042.md", "ADR 42"));
        await Assert.That(await application.Documents.ReadMarkdownAsync(s_workspace, Index, document.Id, cancellationToken)).IsEqualTo(Content);
        await Assert.That(receipt["effects"]!.ToJsonString())
            .IsEqualTo($$"""[{"kind":"created","address":"{{IndexAddress.OfDocument(s_workspace, Index, document.Id)}}"}]""");
        await Assert.That(receipt["difference"]!.GetValue<string>()).IsEqualTo("Document adr-0042.md stored in the new folder Decisions.");
    }

    /// <summary>
    /// A document for a folder that the index has is stored in that folder, and no second folder is made.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task AddDocument_ForAFolderThatExists_StoresTheDocumentInThatFolder(CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication application = await WorldAsync(withIndex: true, cancellationToken);
        IndexFolder folder = await application.Catalogs.CreateFolderAsync(s_workspace, Index, "Decisions", cancellationToken);
        await using IndexRequestDoor door = await OpenAsync(cancellationToken);

        // Act
        JsonObject receipt = IndexRequestDoor.ReceiptOf(await door.ChangeAsync(AddDocument(Guid.NewGuid()), cancellationToken));

        // Assert
        IndexSources sources = await application.Catalogs.SourcesAsync(s_workspace, Index, cancellationToken);
        await Assert.That(sources.Folders.Select(retained => retained.Id)).IsEquivalentTo(new[] { folder.Id });
        await Assert.That(sources.Documents.Single().FolderId).IsEqualTo(folder.Id);
        await Assert.That(receipt["difference"]!.GetValue<string>()).IsEqualTo("Document adr-0042.md stored in folder Decisions.");
    }

    /// <summary>
    /// A second document with a filename that the folder has is refused with <c>already_exists</c>: nothing of the
    /// request is committed, and the caller is told to read again before another request.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task AddDocument_WithAFileNameThatTheFolderHas_IsRefusedAsAlreadyExisting(CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication application = await WorldAsync(withIndex: true, cancellationToken);
        await using IndexRequestDoor door = await OpenAsync(cancellationToken);
        await door.ChangeAsync(AddDocument(Guid.NewGuid()), cancellationToken);

        // Act
        CallToolResult result = await door.ChangeAsync(AddDocument(Guid.NewGuid()), cancellationToken);

        // Assert
        JsonObject receipt = IndexRequestDoor.ReceiptOf(result);
        await Assert.That(result.IsError is true).IsTrue();
        await Assert.That((Code(receipt), Retry(receipt), Outcome(receipt))).IsEqualTo(("already_exists", "refresh", "not_committed"));
        await Assert.That((await application.Catalogs.SourcesAsync(s_workspace, Index, cancellationToken)).Documents.Count).IsEqualTo(1);
    }

    /// <summary>
    /// A document for an index that does not exist is refused with <c>not_found</c>, and nothing is stored.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task AddDocument_ForAnIndexThatDoesNotExist_IsRefusedAsNotFound(CancellationToken cancellationToken)
    {
        // Arrange
        await WorldAsync(withIndex: false, cancellationToken);
        await using IndexRequestDoor door = await OpenAsync(cancellationToken);

        // Act
        CallToolResult result = await door.ChangeAsync(AddDocument(Guid.NewGuid()), cancellationToken);

        // Assert
        JsonObject receipt = IndexRequestDoor.ReceiptOf(result);
        await Assert.That(result.IsError is true).IsTrue();
        await Assert.That((Code(receipt), Retry(receipt), Outcome(receipt))).IsEqualTo(("not_found", "refresh", "not_committed"));
    }

    /// <summary>
    /// The request ID of <c>index.add_document</c> is also the upload ID of the store. An ID that an upload through
    /// another door used is refused for a request, and the ID of a request is refused for an upload afterwards.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task AddDocument_AndAnUploadThroughAnotherDoor_DoNotShareAnId(CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication application = await WorldAsync(withIndex: true, cancellationToken);
        IndexFolder folder = await application.Catalogs.CreateFolderAsync(s_workspace, Index, "Uploads", cancellationToken);
        var uploaded = Guid.NewGuid();
        var requested = Guid.NewGuid();
        await application.Documents.UploadAsync(Upload(uploaded, folder.Id, "first.md"), cancellationToken);
        await using IndexRequestDoor door = await OpenAsync(cancellationToken);

        // Act
        CallToolResult reused = await door.ChangeAsync(AddDocument(uploaded), cancellationToken);
        CallToolResult applied = await door.ChangeAsync(AddDocument(requested), cancellationToken);
        Func<Task> upload = () => application.Documents.UploadAsync(Upload(requested, folder.Id, "second.md"), cancellationToken);

        // Assert
        JsonObject receipt = IndexRequestDoor.ReceiptOf(reused);
        await Assert.That((Code(receipt), Retry(receipt), Outcome(receipt))).IsEqualTo(("request_id_reused", "fix_request", "not_committed"));
        await Assert.That(Outcome(IndexRequestDoor.ReceiptOf(applied))).IsEqualTo("applied");
        await Assert.That(upload).Throws<UploadConflictException>();
        await Assert.That((await application.Catalogs.SourcesAsync(s_workspace, Index, cancellationToken)).Documents.Select(document => document.OriginalFileName))
            .IsEquivalentTo(new[] { "first.md", "adr-0042.md" });
    }

    /// <summary>
    /// An index for a key that the workspace has is refused with <c>already_exists</c> and the address of the index
    /// that exists.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task CreateIndex_WithAKeyThatTheWorkspaceHas_IsRefusedWithTheAddressOfTheIndex(CancellationToken cancellationToken)
    {
        // Arrange
        await WorldAsync(withIndex: true, cancellationToken);
        await using IndexRequestDoor door = await OpenAsync(cancellationToken);

        // Act
        CallToolResult result = await door.ChangeAsync(CreateIndex(Index), cancellationToken);

        // Assert
        JsonObject receipt = IndexRequestDoor.ReceiptOf(result);
        await Assert.That(result.IsError is true).IsTrue();
        await Assert.That((Code(receipt), Retry(receipt), Outcome(receipt))).IsEqualTo(("already_exists", "refresh", "rejected"));
        await Assert.That(receipt["current"]!.ToJsonString()).IsEqualTo($$"""{"index":"{{IndexAddress.OfIndex(s_workspace, Index)}}"}""");
    }

    /// <summary>
    /// A request whose target spells the workspace ID in capitals acts on that workspace, and its repeat in the
    /// usual spelling is the same request: the target is compared as the request type writes it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Target_SpelledInCapitals_IsTheSameRequestAsInItsUsualSpelling(CancellationToken cancellationToken)
    {
        // Arrange
        await WorldAsync(withIndex: false, cancellationToken);
        await using IndexRequestDoor door = await OpenAsync(cancellationToken);
        JsonObject usual = CreateIndex(Index);
        var capitals = (JsonObject)usual.DeepClone();
        capitals["target"] = IndexAddress.Prefix + s_workspace.ToString("D").ToUpperInvariant();

        // Act
        CallToolResult first = await door.ChangeAsync(capitals, cancellationToken);
        CallToolResult second = await door.ChangeAsync(usual, cancellationToken);

        // Assert
        JsonObject applied = IndexRequestDoor.ReceiptOf(first);
        await Assert.That(Outcome(applied)).IsEqualTo("applied").Because(applied.ToJsonString());
        await Assert.That(Outcome(IndexRequestDoor.ReceiptOf(second))).IsEqualTo("already_applied");
    }

    /// <summary>
    /// An index whose key breaks a rule of an index passes the contract, which states types and not rules, and is
    /// refused by the rule with <c>rule_violated</c>. Nothing is stored.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task CreateIndex_WithAKeyThatBreaksARule_IsRefusedAsRuleViolated(CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication application = await WorldAsync(withIndex: false, cancellationToken);
        await using IndexRequestDoor door = await OpenAsync(cancellationToken);

        // Act
        CallToolResult result = await door.ChangeAsync(CreateIndex("Not A Key"), cancellationToken);

        // Assert
        JsonObject receipt = IndexRequestDoor.ReceiptOf(result);
        await Assert.That(result.IsError is true).IsTrue();
        await Assert.That((Code(receipt), Retry(receipt), Outcome(receipt))).IsEqualTo(("rule_violated", "fix_request", "rejected"));
        await Assert.That((await application.Catalogs.CatalogAsync(cancellationToken)).Indexes).IsEmpty();
    }

    /// <summary>
    /// The module with its own registrations and the budgets of a PC, as a host composes it, applies a typed request
    /// once: the schema check passes on a migrated database, the store of the module resolves, and a repeat answers
    /// from the record of requests.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Request_ThroughTheModuleWithItsOwnRegistrations_IsAppliedOnce(CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication application = await WorldAsync(withIndex: false, cancellationToken);
        IndexModule module = LocalIndexModule.Create(Database);
        using var authorization = new RateLimitedAuthorization(new CapabilityAuthorization(null));
        await using InMemoryMcpSession session = await InMemoryMcpSession.StartAsync(module, services =>
        {
            module.ConfigureServices(services);
            services.AddSingleton<IWorkspaceCatalogQueryService>(new SqliteWorkspaceCatalogQueryService(Database));
            services.AddSingleton<ICapabilityAuthorization>(authorization);
        }, cancellationToken);
        var request = JsonSerializer.SerializeToElement(CreateIndex(Index)).EnumerateObject()
            .ToDictionary(member => member.Name, member => (object?)member.Value);

        // Act
        await IndexSqlRegistration.VerifySchemaAsync(Database, cancellationToken);
        CallToolResult first = await session.Client.CallToolAsync(IndexRequestDoor.ChangeTool, request, cancellationToken: cancellationToken);
        CallToolResult second = await session.Client.CallToolAsync(IndexRequestDoor.ChangeTool, request, cancellationToken: cancellationToken);

        // Assert
        JsonObject applied = IndexRequestDoor.ReceiptOf(first);
        await Assert.That(Outcome(applied)).IsEqualTo("applied").Because(applied.ToJsonString());
        await Assert.That(Outcome(IndexRequestDoor.ReceiptOf(second))).IsEqualTo("already_applied");
        await Assert.That((await application.Catalogs.CatalogAsync(cancellationToken)).Indexes.Select(index => index.ShortKey))
            .IsEquivalentTo(new[] { Index });
    }

    private async Task<IndexTestApplication> WorldAsync(bool withIndex, CancellationToken cancellationToken)
    {
        IndexTestApplication application = await IndexRequestDoor.CreateWorldAsync(Database, s_workspace, cancellationToken);
        if (withIndex)
        {
            await application.Catalogs.CreateIndexAsync(s_workspace, Index, "Architecture decisions", "", cancellationToken);
        }

        return application;
    }

    private Task<IndexRequestDoor> OpenAsync(CancellationToken cancellationToken) =>
        IndexRequestDoor.OpenAsync(InstallationKind.Standalone, Database, new CapabilityAuthorization(null), cancellationToken);

    private static JsonObject AddDocument(Guid requestId) => new()
    {
        ["type"] = "index.add_document",
        ["version"] = 1,
        ["requestId"] = requestId.ToString("D"),
        ["target"] = IndexAddress.OfIndex(s_workspace, Index),
        ["input"] = new JsonObject { ["folder"] = "Decisions", ["fileName"] = "adr-0042.md", ["content"] = Content, ["title"] = "ADR 42" }
    };

    private static JsonObject CreateIndex(string shortKey) => new()
    {
        ["type"] = "index.create_index",
        ["version"] = 1,
        ["requestId"] = Guid.NewGuid().ToString("D"),
        ["target"] = IndexAddress.OfWorkspace(s_workspace),
        ["input"] = new JsonObject { ["shortKey"] = shortKey, ["title"] = "Architecture decisions" }
    };

    private static UploadCommand Upload(Guid uploadId, Guid folderId, string fileName) =>
        new(uploadId, new(s_workspace, Index), folderId, fileName, ContentBase64: null, Title: null, Description: null, ContentText: "# Uploaded\n");

    private static string Code(JsonObject receipt) => receipt["code"]?.GetValue<string>() ?? "none";

    private static string Retry(JsonObject receipt) => receipt["retry"]?.GetValue<string>() ?? "none";

    private static string Outcome(JsonObject receipt) => receipt["outcome"]!.GetValue<string>();
}
