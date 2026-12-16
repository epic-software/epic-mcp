using System.Text.Json.Nodes;
using Epic.Index;
using Epic.Index.Requests;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Modules.Index;
using Epic.Modules.Index.Requests;
using Epic.Requests;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests;

/// <summary>
/// Verifies that Index can serve two versions of one request type next to each other. Each version has its own input,
/// text and example, a client finds the versions in the list of request types, and the conformance tests run for each
/// version apart.
/// </summary>
/// <remarks>
/// Every request type of Index has one version today. The second version here is made up: it is
/// <c>index.create_index</c> with <c>key</c> in place of <c>shortKey</c>, beside the request types of the installation.
/// </remarks>
[Property("Boundary", "Contract")]
[Property("Requirement", "request-pipeline")]
public sealed class IndexRequestVersionTests : IDisposable
{
    private const string Catalogue = "epic://contracts/index";
    private static readonly Guid s_workspace = new("9a8d0e88-16d9-4a3c-8d7a-5bd6ff26b902");
    private static readonly RequestType<IndexRequestOperations>[] s_types = [.. IndexRequestTypes.All, new CreateIndexByKey()];

    private static readonly RequestText s_text = new(
        Phrase: "create an index",
        Summary: "Starts a knowledge index in a workspace.",
        Does: "Starts a knowledge index in a workspace on this PC.",
        Target: "Address of the workspace.",
        Example: new(new("e1b7c0d2-5a94-4f3e-9b68-7c2d1f0a8e35"), IndexAddress.OfWorkspace(s_workspace), new IndexByKeyInput("runbooks", "Runbooks")));

    private readonly TemporaryDirectory _directory = new();

    private string Database => Path.Combine(_directory.Path, "epic.db");

    // The request types of the installation with the second version of index.create_index beside the first.
    private static RequestRegistry<IndexRequestOperations> Sut() => IndexRequestCatalog.Create(InstallationKind.Standalone, s_types,
        new Dictionary<(string Type, int Version), RequestText>(IndexRequestCatalog.Texts) { [(CreateIndexRequest.TypeName, 2)] = s_text });

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// The list of request types names both versions of the type, each contract has the input and the example of its
    /// own version, and <c>index_change</c> applies the example of each.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task SecondVersionOfAType_HasAContractAndAnExampleOfItsOwnThatIsApplied(CancellationToken cancellationToken)
    {
        // Arrange
        await IndexRequestDoor.CreateWorldAsync(Database, s_workspace, cancellationToken);
        await using IndexRequestDoor door = await IndexRequestDoor.OpenAsync(InstallationKind.Standalone, Database, new CapabilityAuthorization(null),
            cancellationToken, module: new TypedRequests(Sut()));

        // Act
        JsonObject catalogue = await door.ReadAsync(Catalogue, cancellationToken);
        JsonObject first = await door.ExampleAsync(CreateIndexRequest.TypeName, 1, cancellationToken);
        JsonObject second = await door.ExampleAsync(CreateIndexRequest.TypeName, 2, cancellationToken);
        JsonObject firstReceipt = IndexRequestDoor.ReceiptOf(await door.ChangeAsync(first, cancellationToken));
        JsonObject secondReceipt = IndexRequestDoor.ReceiptOf(await door.ChangeAsync(second, cancellationToken));

        // Assert
        JsonObject entry = catalogue["requestTypes"]!.AsArray().Select(type => type!.AsObject())
            .Single(type => type["type"]!.GetValue<string>() == CreateIndexRequest.TypeName);
        await Assert.That(entry["versions"]!.ToJsonString()).IsEqualTo("""[{"version":1,"state":"supported"},{"version":2,"state":"supported"}]""");
        await Assert.That(first["input"]!.ToJsonString()).IsEqualTo("""{"shortKey":"arch","title":"Architecture decisions"}""");
        await Assert.That(second["input"]!.ToJsonString()).IsEqualTo("""{"key":"runbooks","title":"Runbooks"}""");
        await Assert.That((Made(firstReceipt), Made(secondReceipt))).IsEqualTo(("1 applied arch", "2 applied runbooks"));
    }

    /// <summary>
    /// The description of <c>index_change</c> names no version: it sends a client to the list of request types, which
    /// says the versions that the installation serves. The name of a type with two versions is listed once.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task ChangeTool_WithTwoVersionsOfAType_SendsAClientToTheListOfVersions(CancellationToken cancellationToken)
    {
        // Arrange
        await IndexRequestDoor.CreateWorldAsync(Database, s_workspace, cancellationToken);
        await using IndexRequestDoor door = await IndexRequestDoor.OpenAsync(InstallationKind.Standalone, Database, new CapabilityAuthorization(null),
            cancellationToken, module: new TypedRequests(Sut()));

        // Act
        Tool change = (await door.Client.ListToolsAsync(cancellationToken: cancellationToken))
            .Single(tool => tool.Name == IndexRequestDoor.ChangeTool).ProtocolTool;

        // Assert
        await Assert.That(change.Description).IsEqualTo(
            "Changes Epic Index on this PC with one typed request: create an index or add a document. Before the first use of a type, " +
            "read its contract with index_read: epic://contracts/index lists the types with their versions, and " +
            "epic://contracts/{type}/{version} is one contract. Every change adds: nothing is overwritten or deleted.");
        await Assert.That(change.InputSchema.GetProperty("properties").GetProperty("type").GetProperty("enum").GetRawText())
            .IsEqualTo("""["index.create_index","index.add_document"]""");
    }

    /// <summary>
    /// Over the registry of a shared host, which offers no request type of Index yet, <c>index_change</c> lists no
    /// names, says that no type is offered, and its list of request types is empty.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task ChangeTool_OverTheRegistryOfASharedHost_OffersNoTypeAndSaysSo(CancellationToken cancellationToken)
    {
        // Arrange
        await IndexRequestDoor.CreateWorldAsync(Database, s_workspace, cancellationToken);
        await using IndexRequestDoor door = await IndexRequestDoor.OpenAsync(InstallationKind.Standalone, Database, new CapabilityAuthorization(null),
            cancellationToken, module: new TypedRequests(IndexRequestCatalog.Create(InstallationKind.Shared)));

        // Act
        Tool change = (await door.Client.ListToolsAsync(cancellationToken: cancellationToken))
            .Single(tool => tool.Name == IndexRequestDoor.ChangeTool).ProtocolTool;
        JsonObject catalogue = await door.ReadAsync(Catalogue, cancellationToken);

        // Assert
        await Assert.That(change.Description).IsEqualTo(
            "This installation offers no typed request to change Epic Index. epic://contracts/index lists none.");
        await Assert.That(change.InputSchema.GetProperty("properties").GetProperty("type").GetRawText())
            .IsEqualTo("""{"type":"string","description":"Name of the request type."}""");
        await Assert.That(catalogue.ToJsonString()).IsEqualTo("""{"address":"epic://contracts/index","tool":"index_change","requestTypes":[]}""");
    }

    /// <summary>
    /// A version without a text stops the composition, also when another version of the type has one: the example of
    /// another version does not have the input of this one.
    /// </summary>
    [Test]
    public async Task Version_WithoutATextOfItsOwn_StopsTheComposition()
    {
        // Arrange

        // Act
        Action act = () => IndexRequestCatalog.Create(InstallationKind.Standalone, s_types, IndexRequestCatalog.Texts);

        // Assert
        InvalidOperationException error = (await Assert.That(act).ThrowsExactly<InvalidOperationException>())!;
        await Assert.That(error.Message).IsEqualTo("Version 2 of the request type 'index.create_index' has no text for a model.");
    }

    /// <summary>
    /// The conformance tests run for each version of a type in each kind of installation, and find the version they
    /// run for by its name and its version.
    /// </summary>
    [Test]
    public async Task ConformanceCases_OfATypeWithTwoVersions_AreOneForEachVersion()
    {
        // Arrange

        // Act
        (InstallationKind Kind, string Type, int Version)[] offered = [.. IndexRequestConformanceTests.OfferedOf(s_types)];
        RequestType<IndexRequestOperations> found = IndexRequestConformanceTests.Find(s_types, CreateIndexRequest.TypeName, 2);

        // Assert
        await Assert.That(offered).IsEquivalentTo(
            from kind in new[] { InstallationKind.Standalone, InstallationKind.Connected }
            from type in new[] { (CreateIndexRequest.TypeName, 1), (AddDocumentRequest.TypeName, 1), (CreateIndexRequest.TypeName, 2) }
            select (kind, type.Item1, type.Item2));
        await Assert.That(found).IsSameReferenceAs(s_types[^1]);
    }

    // The version of a receipt, its outcome and the key at the end of the address of the index it made.
    private static string Made(JsonObject receipt) =>
        $"{receipt["version"]} {receipt["outcome"]} {receipt["effects"]?[0]?["address"]?.GetValue<string>().Split('/')[^1]}";

    /// <summary>
    /// The tools of Index over the request types of a test, as the Index module registers them over its own.
    /// </summary>
    private sealed class TypedRequests(RequestRegistry<IndexRequestOperations> requests) : IMcpModule
    {
        public string Id => IndexModule.ModuleId;
        public IReadOnlyCollection<McpFeature> Features => [];
        public IReadOnlyCollection<ModuleCapability> Capabilities => [];

        public void ConfigureServices(IServiceCollection services)
        {
        }

        public void ConfigureMcp(IMcpServerBuilder server)
        {
            server.Services.AddRequestLog();
            server.Services.AddSingleton(provider => new IndexRequests(requests, new(provider.GetRequiredService<IndexChanges>()),
                provider.GetRequiredService<IRequestRecorder>()));
            IndexToolSurface.Register(server, connected: false, requests, IndexStoragePorts.All);
        }

        public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken) => ValueTask.CompletedTask;
    }

    private sealed record IndexByKeyInput(string Key, string Title);

    private sealed class CreateIndexByKey()
        : RequestType<IndexRequestOperations, IndexWorkspaceScope, IndexByKeyInput>(CreateIndexRequest.TypeName, 2, "workspace")
    {
        private static readonly string[] s_actions = [IndexActions.Write];

        public override IReadOnlyList<string>? ActionsIn(InstallationKind kind) => s_actions;

        protected override IndexWorkspaceScope? ReadTarget(string address) => IndexAddress.ReadWorkspace(address);

        protected override string AddressOf(IndexWorkspaceScope target) => IndexAddress.OfWorkspace(target.WorkspaceId);

        protected override ValueTask<RequestResult> RunAsync(IndexRequestOperations services,
            RequestCall<IndexWorkspaceScope, IndexByKeyInput> request, CancellationToken cancellationToken)
        {
            IndexChange change = services.Changes.CreateIndex(new(request.Entry, request.Budget), request.Target.WorkspaceId, request.Input.Key,
                request.Input.Title, description: "", cancellationToken);
            return change is IndexChange.Committed committed
                ? ValueTask.FromResult<RequestResult>(new RequestResult.Applied(committed.Made.Effects, committed.Made.Difference, committed.Repeated))
                : throw new InvalidOperationException("The store refused the index.");
        }
    }
}
