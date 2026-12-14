using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Configuration;
using Epic.Database.Migrations;
using Epic.Index;
using Epic.Index.Data.Sql;
using Epic.Infra.Sqlite;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Modules.Index;
using Epic.Modules.Index.Composition;
using Epic.Modules.Workspace;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Contracts.WorkItems;
using Epic.Workspace.Data.Sql;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests;

[Property("Requirement", "ado-work-item-index-document")]
public sealed class WorkItemIndexTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private string Database => Path.Combine(_directory.Path, "epic.db");
    private IndexTestApplication Sut => new(new IndexTestStore(Database, new SqliteWorkspaceCatalogQueryService(Database)));

    private static readonly Guid s_workspaceId = new("10000000-0000-0000-0000-000000000001");
    private const string SourceUrl = "https://dev.azure.com/example/Project/_workitems/edit/42";
    private const string Dossier = """
        # Dossier: Checkout

        ## Executive summary
        Story 42 requires accepting valid orders. Test case 43 describes coverage; no execution result was supplied.

        ## Facts
        | Id | Claim | Value | Valid for | Page | Sourced? |
        | --- | --- | --- | --- | --- | --- |
        | F1 | Work item state | Active | Current snapshot | N/A | Yes, [WI 42](https://dev.azure.com/example/Project/_workitems/edit/42) |

        # Requirements
        | Id | Claim | Value | Valid for | Page | Sourced? |
        | --- | --- | --- | --- | --- | --- |
        | R1 | Accept valid orders | Acceptance criterion | Checkout | N/A | Yes, [WI 42](https://dev.azure.com/example/Project/_workitems/edit/42) |

        ## People
        | Name | Role and organization | What they did or said |
        | --- | --- | --- |

        ## Opinions
        | Holder | Position | Page |
        | --- | --- | --- |
        """;

    public void Dispose() => _directory.Dispose();

    [Test]
    public async Task SeparateCalls_ReadEvidenceThenUploadTheRequestedReportAsDocumentBody()
    {
        // Arrange
        (string? database, Guid folderId) = await PrepareAsync(_directory.Path);
        var source = new Source();
        await using WireFixture fixture = await WireFixture.StartAsync(new AgentModule(database, source, new Authorization()));
        IList<McpClientTool> tools = await fixture.Client.ListToolsAsync();

        // Act
        JsonNode? actual = (tools.Where(tool => tool.Name == "workspace_work_item_read").Single()).ProtocolTool.Meta?["ui"];

        // Assert
        await Assert.That(actual).IsNull();
        await Assert.That(tools).DoesNotContain(tool => tool.Name == "index_work_item_dossier_save");
        McpClientTool catalogTool = await Assert.That(tools.Where(tool => tool.Name == "index_catalog")).HasSingleItem();
        await Assert.That(catalogTool.ProtocolTool.Meta?["ui"]?["resourceUri"]).IsNull();
        await Assert.That(new WorkspaceModule(Epic.Testing.NoDatabase.Path).Features).Contains(feature => feature.Name == "workspace_work_item_read");
        await Assert.That(LocalIndexModule.Create(Epic.Testing.NoDatabase.Path).Features).Contains(feature => feature.Name == "index_upload");

        CallToolResult evidence = await fixture.Client.CallToolAsync("workspace_work_item_read", new Dictionary<string, object?> { ["workItemId"] = 42 });
        await Assert.That(evidence.IsError).IsNotEqualTo(true);
        await Assert.That(evidence.StructuredContent!.Value.GetProperty("markdown").GetString()).IsEqualTo(Source.Markdown);
        await Assert.That(evidence.StructuredContent.Value.GetProperty("sourceUrl").GetString()).IsEqualTo(SourceUrl);
        var instructions = ((await Assert.That(evidence.Content[0]).IsTypeOf<TextContentBlock>())!).Text;
        await Assert.That(instructions).StartsWith(Source.Instructions);
        await Assert.That(instructions).Contains("only when the user explicitly requests saving");
        await Assert.That(instructions).DoesNotContain("index_");
        await Assert.That(evidence.StructuredContent.Value.GetProperty("dossierTemplate").GetString()).IsEqualTo(Source.Template);
        await Assert.That(await CountAsync(database)).IsEqualTo(0L);
        CallToolResult catalog = await fixture.Client.CallToolAsync("index_catalog");
        JsonElement navigation = catalog.StructuredContent!.Value;
        await Assert.That(navigation.GetProperty("indexes")[0].GetProperty("shortKey").GetString()).IsEqualTo("research");
        await Assert.That(navigation.EnumerateObject().Select(property => property.Name)).IsEquivalentTo(["dataNotice", "workspaces", "indexes", "storage"]);
        JsonElement index = navigation.GetProperty("indexes")[0];
        var sourceScope = new Dictionary<string, object?>
        {
            ["workspaceId"] = index.GetProperty("workspaceId").GetGuid(),
            ["shortKey"] = index.GetProperty("shortKey").GetString()
        };
        CallToolResult sources = await fixture.Client.CallToolAsync("index_sources", sourceScope);
        await Assert.That(sources.IsError).IsNotEqualTo(true);
        await Assert.That(sources.StructuredContent!.Value.GetProperty("folders")[0].GetProperty("id").GetGuid()).IsEqualTo(folderId);
        CallToolResult saved = await fixture.Client.CallToolAsync("index_upload", Arguments(folderId));
        await Assert.That(saved.IsError).IsNotEqualTo(true);
        JsonElement receipt = saved.StructuredContent!.Value.GetProperty("receipt");
        var documentId = receipt.GetProperty("documentId").GetString()!;
        CallToolResult refreshed = await fixture.Client.CallToolAsync("index_sources", sourceScope);
        JsonElement metadata = await Assert.That(refreshed.StructuredContent!.Value.GetProperty("documents").EnumerateArray()).HasSingleItem();
        await Assert.That(documentId).Matches("^[0123456789abcdefghjkmnpqrstvwxyz]{8}$");
        await Assert.That(metadata.GetProperty("title").GetString()).IsEqualTo("Checkout");
        await Assert.That(metadata.GetProperty("description").GetString()).IsEqualTo("Work item dossier");
        var markdown = await Sut.Documents.ReadMarkdownAsync(s_workspaceId, "research", documentId, CancellationToken.None);
        await Assert.That(markdown).IsEqualTo(Dossier.ReplaceLineEndings("\n"));
        await Assert.That(metadata.GetProperty("size").GetInt64()).IsEqualTo(Encoding.UTF8.GetByteCount(markdown));
        await Assert.That(markdown).DoesNotContain("\r");
        await Assert.That(markdown).IsNotEqualTo(Source.Markdown);
        await Assert.That(source.Reads).IsEqualTo(1);
        await Assert.That(await CountAsync(database)).IsEqualTo(1L);

        CallToolResult duplicate = await fixture.Client.CallToolAsync("index_upload", Arguments(folderId));
        await Assert.That(duplicate.IsError).IsTrue();
        await Assert.That(await CountAsync(database)).IsEqualTo(1L);
    }

    /// <summary>
    /// Keeps source evidence available through the production Workspace tools without enabling Index operations.
    /// </summary>
    /// <remarks>The public registration may include other Workspace tools. This case requires exactly one workspace_work_item_read tool and no Index tool, then checks the complete source response.</remarks>
    [Test]
    public async Task WorkspaceOnly_ReturnsDossierEvidenceWithoutAdvertisingIndex()
    {
        // Arrange
        (string? database, Guid _) = await PrepareAsync(_directory.Path);
        await using WireFixture fixture = await WireFixture.StartAsync(new AgentModule(database, new Source(), new Authorization(), includeIndex: false));
        IList<McpClientTool> tools = await fixture.Client.ListToolsAsync();

        // Act
        IEnumerable<McpClientTool> actual = tools.Where(candidate => candidate.Name == "workspace_work_item_read");

        // Assert
        McpClientTool tool = await Assert.That(actual).HasSingleItem();
        await Assert.That(tools).DoesNotContain(candidate => candidate.Name.StartsWith("index_", StringComparison.Ordinal));
        await Assert.That(tool.Description).DoesNotContain("index_work_item_dossier_save");

        CallToolResult result = await fixture.Client.CallToolAsync(tool.Name, new Dictionary<string, object?> { ["workItemId"] = 42 });
        await Assert.That(result.IsError).IsNotEqualTo(true);
        await Assert.That(result.StructuredContent!.Value.GetProperty("markdown").GetString()).IsEqualTo(Source.Markdown);
        await Assert.That(result.StructuredContent.Value.GetProperty("dossierTemplate").GetString()).IsEqualTo(Source.Template);
        var instructions = ((await Assert.That(result.Content[0]).IsTypeOf<TextContentBlock>())!).Text;
        await Assert.That(instructions).Contains("Return the dossier in the conversation.");
        await Assert.That(instructions).DoesNotContain("index_catalog");
        await Assert.That(instructions).DoesNotContain("index_work_item_dossier_save");
    }

    [Test]
    [Arguments("workspace.read", "workspace_work_item_read")]
    [Arguments("index.read", "index_catalog")]
    [Arguments("index.read", "index_sources")]
    [Arguments("index.write", "index_upload")]
    public async Task AgentWorkflow_EnforcesEachPermissionWithoutSavingADocument(string denied, string tool)
    {
        // Arrange
        (string? database, Guid folderId) = await PrepareAsync(_directory.Path);
        var source = new Source();
        await using WireFixture fixture = await WireFixture.StartAsync(new AgentModule(database, source, new Authorization { Denied = denied }));
        Dictionary<string, object?> arguments = tool switch
        {
            "workspace_work_item_read" => new Dictionary<string, object?> { ["workItemId"] = 42 },
            "index_upload" => Arguments(folderId),
            "index_sources" => new Dictionary<string, object?> { ["workspaceId"] = s_workspaceId, ["shortKey"] = "research" },
            _ => new Dictionary<string, object?>()
        };

        // Act
        CallToolResult result = await fixture.Client.CallToolAsync(tool, arguments);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(source.Reads).IsEqualTo(0);
        await Assert.That(await CountAsync(database)).IsEqualTo(0L);
    }

    [Test]
    [Arguments("Plain text with no dossier headings.")]
    [Arguments("# Another source\n\n## Custom section\n| Different | Columns |\n| --- | --- |\n")]
    [Arguments("# Dossier: <title>\n\n## Facts\nAn incomplete source report remains valid Markdown.")]
    public async Task Upload_PreservesSourceFormattingWithoutApplyingAReportSchema(string markdown)
    {
        // Arrange
        (string? database, Guid folderId) = await PrepareAsync(_directory.Path);
        IndexTestApplication.IndexToolCalls tools = Sut.Tools(new Authorization());

        // Act
        CallToolResult saved = tools.Upload(Guid.NewGuid(), s_workspaceId, "research", folderId, "report.md",
            Encode(markdown), null, null, CancellationToken.None);

        // Assert
        await Assert.That(saved.IsError).IsNotEqualTo(true);
        var id = saved.StructuredContent!.Value.GetProperty("receipt").GetProperty("documentId").GetString()!;
        await Assert.That(tools.Read(s_workspaceId, "research", id).StructuredContent!.Value.GetProperty("markdown").GetString()).IsEqualTo(markdown);
        await Assert.That(await CountAsync(database)).IsEqualTo(1L);
    }

    [Test]
    [Arguments("workspace")]
    [Arguments("index")]
    [Arguments("folder")]
    [Arguments("filename")]
    [Arguments("utf8")]
    [Arguments("size")]
    public async Task Upload_RejectsInvalidDestinationNamesEncodingAndOversizedBodies(string defect)
    {
        // Arrange
        (string? database, Guid folderId) = await PrepareAsync(_directory.Path);
        var contentBase64 = defect switch
        {
            "utf8" => "/w==",
            "size" => Convert.ToBase64String(new byte[10 * 1024 * 1024 + 1]),
            _ => Encode(Dossier)
        };

        // Act
        CallToolResult result = Sut.Tools(new Authorization()).Upload(Guid.NewGuid(),
            defect == "workspace" ? Guid.NewGuid() : s_workspaceId, defect == "index" ? "other" : "research",
            defect == "folder" ? Guid.NewGuid() : folderId, defect == "filename" ? "../work-item-42.md" : "work-item-42.md",
            contentBase64, null, null, CancellationToken.None);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(await CountAsync(database)).IsEqualTo(0L);
    }

    [Test]
    public async Task Upload_CancellationAndPayloadFailureLeaveNoPartialDocument()
    {
        // Arrange
        (string? database, Guid folderId) = await PrepareAsync(_directory.Path);
        IndexTestApplication.IndexToolCalls tools = Sut.Tools(new Authorization());
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        // Act
        Func<CallToolResult> act = () => tools.Upload(Guid.NewGuid(),
            s_workspaceId, "research", folderId, "work-item-42.md", Encode(Dossier), null, null, cancellation.Token);

        // Assert
        await Assert.That(act).Throws<OperationCanceledException>();
        await Assert.That(await CountAsync(database)).IsEqualTo(0L);
        await SqlAsync(database, "CREATE TRIGGER FailDossier BEFORE INSERT ON IndexDocumentPayloads BEGIN SELECT RAISE(ABORT, 'test rollback'); END;");
        CallToolResult failed = tools.Upload(Guid.NewGuid(), s_workspaceId, "research", folderId, "work-item-42.md", Encode(Dossier), null, null, CancellationToken.None);
        await Assert.That(failed.IsError).IsTrue();
        await Assert.That(await CountAsync(database)).IsEqualTo(0L);
    }

    [Test]
    [Arguments(null, "report")]
    [Arguments("Chosen report title", "Chosen report title")]
    public async Task Upload_UsesExplicitMetadataOrTheFilenameInsteadOfParsingSourceHeadings(string? title, string expected)
    {
        // Arrange
        (string? database, Guid folderId) = await PrepareAsync(_directory.Path);
        IndexTestApplication.IndexToolCalls tools = Sut.Tools(new Authorization());

        // Act
        CallToolResult result = tools.Upload(Guid.NewGuid(), s_workspaceId, "research", folderId, "report.md",
            Encode(Dossier), title, null, CancellationToken.None);

        // Assert
        await Assert.That(result.IsError).IsNotEqualTo(true);
        await Assert.That(result.StructuredContent!.Value.GetProperty("created").GetBoolean()).IsTrue();
        JsonElement metadata = await Assert.That(tools.Sources(s_workspaceId, "research").StructuredContent!.Value.GetProperty("documents").EnumerateArray()).HasSingleItem();
        await Assert.That(metadata.GetProperty("title").GetString()).IsEqualTo(expected);
    }

    private static string Encode(string markdown) => Convert.ToBase64String(Encoding.UTF8.GetBytes(markdown));

    private static Dictionary<string, object?> Arguments(Guid folderId) => new()
    {
        ["uploadId"] = Guid.NewGuid(),
        ["workspaceId"] = s_workspaceId,
        ["shortKey"] = "research",
        ["folderId"] = folderId,
        ["fileName"] = "work-item-42.md",
        ["contentBase64"] = Encode(Dossier.ReplaceLineEndings("\n")),
        ["title"] = "Checkout",
        ["description"] = "Work item dossier"
    };

    private static async Task<(string Database, Guid FolderId)> PrepareAsync(string directory)
    {
        var database = Path.Combine(directory, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(database);
        await SqlAsync(database, """
            INSERT INTO Workspaces (WorkspaceId, OrganizationId, Code, Name) VALUES
            ('10000000-0000-0000-0000-000000000001', '20000000-0000-0000-0000-000000000001', 'team', 'Team');
            """);
        var documents = new IndexTestApplication(new IndexTestStore(database, new SqliteWorkspaceCatalogQueryService(database)));
        await documents.Catalogs.CreateIndexAsync(s_workspaceId, "research", "Research", "", CancellationToken.None);
        return (database, (await documents.Catalogs.CreateFolderAsync(s_workspaceId, "research", "Work items", CancellationToken.None)).Id);
    }

    private static async Task SqlAsync(string database, string sql)
    {
        await using var db = new SqliteConnection(EpicDatabase.ConnectionString(database));
        await db.OpenAsync();
        await using SqliteCommand command = db.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<long> CountAsync(string database)
    {
        await using var db = new SqliteConnection(EpicDatabase.ConnectionString(database));
        await db.OpenAsync();
        await using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT count(*) FROM IndexDocuments";
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private sealed class Source : IWorkItemReportService
    {
        internal const string Template = "# Source dossier: <title>";
        internal const string Instructions = "Summarize the source evidence.";
        internal const string Markdown = "# User Story 42: Checkout\r\nState: Active\r\nAccept valid orders.\r\n## Test Case 43\r\n1. Place an order.\r\n";
        internal int Reads { get; private set; }
        public async Task<WorkItemReportDto> GenerateReportAsync(int workItemId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Assert.That(workItemId).IsEqualTo(42);
            Reads++;
            return new WorkItemReportDto(42, "Checkout", SourceUrl, Markdown, Template, Instructions);
        }
    }

    private sealed class Authorization : ICapabilityAuthorization
    {
        internal string? Denied { get; init; }
        public bool Allows(string action) => action != Denied;
        public void Demand(string action)
        {
            if (!Allows(action))
            {
                throw new CapabilityDeniedException(action);
            }
        }
    }

    private sealed class AgentModule(string database, Source source, Authorization authorization, bool includeIndex = true) : IMcpModule
    {
        public string Id => "agent-workflow";
        public IReadOnlyCollection<McpFeature> Features => [];
        public IReadOnlyCollection<ModuleCapability> Capabilities => [];
        public void ConfigureServices(IServiceCollection services)
        {
            services.AddSingleton<IWorkspaceCatalogQueryService>(new SqliteWorkspaceCatalogQueryService(database));
            services.AddIndexDataSql(database);
            services.AddSingleton<IndexCatalogs>();
            services.AddSingleton<IIndexCatalogs>(static provider => provider.GetRequiredService<IndexCatalogs>());
            services.AddSingleton<IIndexAccess>(static provider => provider.GetRequiredService<IndexCatalogs>());
            services.AddSingleton<IndexSummaries>();
            services.AddSingleton<IIndexDossiers, IndexDossiers>();
            services.AddSingleton<IndexDocuments>();
            services.AddSingleton<IIndexDocuments>(static provider => provider.GetRequiredService<IndexDocuments>());
            services.AddSingleton<IIndexDocumentReader>(static provider => provider.GetRequiredService<IndexDocuments>());
            services.AddSingleton(new WorkItemReports(source));
            services.AddSingleton<ICapabilityAuthorization>(authorization);
        }
        public void ConfigureMcp(IMcpServerBuilder server)
        {
            new WorkspaceModule(Epic.Testing.NoDatabase.Path).ConfigureMcp(server);
            if (includeIndex)
            {
                LocalIndexModule.Create(Epic.Testing.NoDatabase.Path).ConfigureMcp(server);
            }
        }
        public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken) =>
            IndexSqlRegistration.VerifySchemaAsync(database, cancellationToken);
    }
}
