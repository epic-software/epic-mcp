using Epic.Index;
using Epic.Index.Data.Sql;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Modules.Index;
using Epic.Modules.Index.Composition;
using Epic.Modules.Index.Requests;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.ContractTests;

/// <summary>
/// Verifies that the Index module works on the storage its host supplies and opens no SQLite database then.
/// </summary>
[Property("Requirement", "database-connection-policy")]
public sealed class IndexModuleStorageTests
{
    private static readonly Guid s_workspace = new("4f0c2a7e-6b1d-4e58-9a3f-2d7c8e1b5a60");

    private static readonly string[] s_summaryTools =
        [IndexTools.ReadSummaryName, IndexTools.SaveSummaryName, IndexTools.RequestSummaryName, IndexTools.SummaryStatusName];

    private static readonly string[] s_requestTools = [IndexRequestTools.ReadName, IndexRequestTools.ChangeName];

    [Test]
    public async Task ConfigureServices_StorageSuppliedByHost_RegistersThatStorageAndNoSqliteStore()
    {
        // Arrange
        var storage = new RecordingStorage();
        var module = new IndexModule(storage);
        var services = new ServiceCollection();

        // Act
        module.ConfigureServices(services);

        // Assert
        await Assert.That(storage.Configured).IsSameReferenceAs(services);
        await Assert.That(services.Count(IsOfSqliteStorage)).IsEqualTo(0);
    }

    [Test]
    public async Task InitializeAsync_StorageSuppliedByHost_ChecksThatStorageWithTheServicesAndTokenOfTheHost()
    {
        // Arrange
        var storage = new RecordingStorage();
        var module = new IndexModule(storage);
        await using ServiceProvider services = new ServiceCollection().BuildServiceProvider();
        using var caller = new CancellationTokenSource();

        // Act
        await module.InitializeAsync(services, caller.Token);

        // Assert
        await Assert.That(storage.Initialized).IsSameReferenceAs(services);
        await Assert.That(storage.InitializedWith).IsEqualTo(caller.Token);
    }

    [Test]
    public async Task InitializeAsync_StorageThatIsNotReady_PassesTheFailureOfTheStorageOn()
    {
        // Arrange
        var failure = new InvalidOperationException("The storage is not prepared.");
        var module = new IndexModule(new RecordingStorage { Failure = failure });
        await using ServiceProvider services = new ServiceCollection().BuildServiceProvider();

        // Act
        Func<Task> act = () => module.InitializeAsync(services, CancellationToken.None).AsTask();

        // Assert
        InvalidOperationException? thrown = await Assert.That(act).ThrowsExactly<InvalidOperationException>();
        await Assert.That(thrown).IsSameReferenceAs(failure);
    }

    [Test]
    public async Task Constructor_NoStorage_IsRefused()
    {
        // Arrange
        Action act = () => _ = new IndexModule((IIndexStorageProvider)null!);

        // Act and assert
        ArgumentNullException? thrown = await Assert.That(act).ThrowsExactly<ArgumentNullException>();
        await Assert.That(thrown!.ParamName).IsEqualTo("storage");
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task Features_StorageThatServesNoPort_LeavesOutExactlyTheSummaryAndRequestTools()
    {
        // Arrange
        McpFeature[] all = [.. new IndexModule(new RecordingStorage { Ports = IndexStoragePorts.All }).Features];
        var module = new IndexModule(new RecordingStorage { Ports = IndexStoragePorts.None });
        McpFeature[] expectedMissing = [.. s_summaryTools.Concat(s_requestTools).Select(name => new McpFeature("tool", name))];

        // Act
        McpFeature[] actual = [.. module.Features];

        // Assert
        await Assert.That(all.Except(actual)).IsEquivalentTo(expectedMissing);
        await Assert.That(actual.Except(all)).IsEmpty();
    }

    [Test]
    [EpicRequirement("index-module")]
    [Arguments(IndexStoragePorts.None, new[] { IndexTools.ReadSummaryName, IndexTools.SaveSummaryName, IndexTools.RequestSummaryName, IndexTools.SummaryStatusName, IndexRequestTools.ReadName, IndexRequestTools.ChangeName })]
    [Arguments(IndexStoragePorts.Summaries, new[] { IndexRequestTools.ReadName, IndexRequestTools.ChangeName })]
    [Arguments(IndexStoragePorts.Changes, new[] { IndexTools.ReadSummaryName, IndexTools.SaveSummaryName, IndexTools.RequestSummaryName, IndexTools.SummaryStatusName })]
    public async Task ListTools_StorageThatServesSomePorts_ListsEveryToolButThoseOfTheUnservedPorts(IndexStoragePorts ports, string[] expectedMissing,
        CancellationToken cancellationToken)
    {
        // Arrange
        string[] all = [.. (await ToolSurface.ListAsync(new IndexModule(new RecordingStorage { Ports = IndexStoragePorts.All }),
            cancellationToken: cancellationToken)).Select(tool => tool.Name)];
        var module = new IndexModule(new RecordingStorage { Ports = ports });

        // Act
        string[] actual = [.. (await ToolSurface.ListAsync(module, cancellationToken: cancellationToken)).Select(tool => tool.Name)];

        // Assert
        await Assert.That(all.Except(actual, StringComparer.Ordinal)).IsEquivalentTo(expectedMissing);
        await Assert.That(actual.Except(all, StringComparer.Ordinal)).IsEmpty();
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task CatalogTool_StorageThatRegistersOnlyThePortsOfTheIndexes_ListsTheWorkspace(CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        string database = Path.Combine(directory.Path, "epic.db");
        await IndexRequestDoor.CreateWorldAsync(database, s_workspace, cancellationToken);
        IndexModule module = OnlyThePortsOfTheIndexes(database);

        // Act
        CallToolResult actual = await RegisteredTools.InvokeAsync(module, services => Compose(module, services, database),
            IndexTools.CatalogName, new { }, cancellationToken);

        // Assert
        await Assert.That(actual.IsError).IsNull();
        await Assert.That(actual.StructuredContent!.Value.GetProperty("workspaces")[0].GetProperty("id").GetString()).IsEqualTo(s_workspace.ToString("D"));
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task CreateTool_StorageThatRegistersOnlyThePortsOfTheIndexes_CreatesTheIndex(CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        string database = Path.Combine(directory.Path, "epic.db");
        await IndexRequestDoor.CreateWorldAsync(database, s_workspace, cancellationToken);
        IndexModule module = OnlyThePortsOfTheIndexes(database);

        // Act
        CallToolResult actual = await RegisteredTools.InvokeAsync(module, services => Compose(module, services, database),
            IndexTools.CreateName, new { workspaceId = s_workspace, shortKey = "arch", title = "Architecture decisions" }, cancellationToken);

        // Assert
        await Assert.That(actual.IsError).IsNull();
        await Assert.That(actual.StructuredContent!.Value.GetProperty("shortKey").GetString()).IsEqualTo("arch");
    }

    [Test]
    [EpicRequirement("index-module")]
    [Arguments(IndexStoragePorts.None, false, false)]
    [Arguments(IndexStoragePorts.Summaries, true, false)]
    [Arguments(IndexStoragePorts.Changes, false, true)]
    [Arguments(IndexStoragePorts.All, true, true)]
    public async Task ConfigureServices_StoragePorts_RegistersTheOperationsOfTheServedPortsOnly(IndexStoragePorts ports, bool expectedSummaries,
        bool expectedChanges)
    {
        // Arrange
        var module = new IndexModule(new RecordingStorage { Ports = ports });
        var services = new ServiceCollection();

        // Act
        module.ConfigureServices(services);

        // Assert
        bool summaries = services.Any(descriptor => descriptor.ServiceType == typeof(IndexSummaries));
        bool changes = services.Any(descriptor => descriptor.ServiceType == typeof(IndexChanges));
        await Assert.That((summaries, changes)).IsEqualTo((expectedSummaries, expectedChanges));
    }

    [Test]
    [EpicRequirement("index-module")]
    [Arguments(IndexStoragePorts.None, "")]
    [Arguments(IndexStoragePorts.Summaries, "index_document_summary_save takes no storage and writes on this PC. ")]
    [Arguments(IndexStoragePorts.Changes, "index_change takes no storage and writes on this PC. ")]
    [Arguments(IndexStoragePorts.All, "index_change and index_document_summary_save take no storage and write on this PC. ")]
    public async Task ConfigureServices_ConnectedStoragePorts_NamesOnlyTheServedToolsThatWriteOnThisPc(IndexStoragePorts ports, string expected)
    {
        // Arrange
        const string Before = "wants shared. ";
        const string After = "index_fetch copies";
        var module = new IndexModule(new RecordingStorage { Ports = ports }, new NamedHost());
        var services = new ServiceCollection();
        module.ConfigureServices(services);
        await using ServiceProvider provider = services.BuildServiceProvider();

        // Act
        string instructions = provider.GetRequiredService<IOptions<McpServerOptions>>().Value.ServerInstructions!;

        // Assert
        int start = instructions.IndexOf(Before, StringComparison.Ordinal) + Before.Length;
        string localWrites = instructions[start..instructions.IndexOf(After, StringComparison.Ordinal)];
        await Assert.That(localWrites).IsEqualTo(expected);
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task LocalIndexModuleCreate_DatabasePath_ListsTheFeaturesOfAStorageThatServesEveryPort()
    {
        // Arrange
        McpFeature[] expected = [.. new IndexModule(new RecordingStorage { Ports = IndexStoragePorts.All }).Features];

        // Act
        IndexModule actual = LocalIndexModule.Create(NoDatabase.Path);

        // Assert
        await Assert.That(actual.Features).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task LocalIndexModuleCreate_NoHostSettings_IsNotConnected()
    {
        // Arrange
        string databasePath = NoDatabase.Path;

        // Act
        IndexModule actual = LocalIndexModule.Create(databasePath);

        // Assert
        await Assert.That(actual.Connected).IsFalse();
    }

    [Test]
    [EpicRequirement("index-module")]
    public async Task LocalIndexModuleCreate_HostSettings_IsConnected()
    {
        // Arrange
        string databasePath = NoDatabase.Path;

        // Act
        IndexModule actual = LocalIndexModule.Create(databasePath, ConnectedIndex.Settings);

        // Assert
        await Assert.That(actual.Connected).IsTrue();
    }

    // A storage on the SQLite database that registers the ports of the indexes and nothing else, so no call can resolve another port.
    private static IndexModule OnlyThePortsOfTheIndexes(string database) => new(new RecordingStorage
    {
        Ports = IndexStoragePorts.None,
        Registers = services =>
        {
            services.AddIndexDataSql(database);
            services.RemoveAll<IIndexSummaryStore>();
            services.RemoveAll<IIndexChangeStore>();
            services.RemoveAll<IIndexPublishReceipts>();
        }
    });

    private static void Compose(IndexModule module, IServiceCollection services, string database)
    {
        module.ConfigureServices(services);
        services.AddSingleton<IWorkspaceCatalogQueryService>(new SqliteWorkspaceCatalogQueryService(database));
        services.AddSingleton<ICapabilityAuthorization>(new CapabilityAuthorization(null));
    }

    // A service whose implementation, or whose service type, comes from the SQLite adapter of the module.
    private static bool IsOfSqliteStorage(ServiceDescriptor descriptor) =>
        descriptor.ServiceType.Assembly == typeof(IndexSqlRegistration).Assembly
        || descriptor.ImplementationType?.Assembly == typeof(IndexSqlRegistration).Assembly
        || descriptor.ServiceType.GenericTypeArguments.Any(argument => argument.Assembly == typeof(IndexSqlRegistration).Assembly);

    // The indexes of a host that registers nothing: the module is connected, and no test here calls the host.
    private sealed class NamedHost : IIndexHostProvider
    {
        public string Address => "https://host.example.test/";

        public void ConfigureServices(IServiceCollection services)
        {
        }
    }

    private sealed class RecordingStorage : IIndexStorageProvider
    {
        public IndexStoragePorts Ports { get; init; } = IndexStoragePorts.All;

        public IServiceCollection? Configured { get; private set; }

        public IServiceProvider? Initialized { get; private set; }

        public CancellationToken InitializedWith { get; private set; }

        public Exception? Failure { get; init; }

        // What the storage registers, as a real storage would; nothing when null.
        public Action<IServiceCollection>? Registers { get; init; }

        public void ConfigureServices(IServiceCollection services)
        {
            Configured = services;
            Registers?.Invoke(services);
        }

        public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken)
        {
            Initialized = services;
            InitializedWith = cancellationToken;
            return Failure is null ? ValueTask.CompletedTask : ValueTask.FromException(Failure);
        }
    }
}
