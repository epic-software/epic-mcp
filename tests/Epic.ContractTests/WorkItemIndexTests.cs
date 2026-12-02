using System.Text;
using System.Text.Json;
using Epic.Configuration;
using Epic.Database.Migrations;
using Epic.Index;
using Epic.Index.Data.Sql;
using Epic.Infra.Sqlite;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Modules.Index;
using Epic.Modules.Workspace;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Contracts.WorkItems;
using Epic.Workspace.Data.Sql;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Epic.ContractTests;

[Trait("Requirement", "ado-work-item-index-document")]
public sealed class WorkItemIndexTests
{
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

    [Fact]
    public async Task SeparateCalls_ReadEvidenceThenUploadTheRequestedReportAsDocumentBody()
    {
        using var directory = new TemporaryDirectory();
        (string? database, Guid folderId) = await PrepareAsync(directory.Path);
        var source = new Source();
        await using WireFixture fixture = await WireFixture.StartAsync(new AgentModule(database, source, new Authorization()));
        IList<McpClientTool> tools = await fixture.Client.ListToolsAsync();
        Assert.Null(Assert.Single(tools, tool => tool.Name == "open_work_item").ProtocolTool.Meta?["ui"]);
        Assert.DoesNotContain(tools, tool => tool.Name == "index_work_item_dossier_save");
        McpClientTool catalogTool = Assert.Single(tools, tool => tool.Name == "index_catalog");
        Assert.Null(catalogTool.ProtocolTool.Meta?["ui"]?["resourceUri"]);
        Assert.Contains(new WorkspaceModule().Features, feature => feature.Name == "open_work_item");
        Assert.Contains(new IndexModule().Features, feature => feature.Name == "index_upload");

        CallToolResult evidence = await fixture.Client.CallToolAsync("open_work_item", new Dictionary<string, object?> { ["workItemId"] = 42 });
        Assert.NotEqual(true, evidence.IsError);
        Assert.Equal(Source.Markdown, evidence.StructuredContent!.Value.GetProperty("markdown").GetString());
        Assert.Equal(SourceUrl, evidence.StructuredContent.Value.GetProperty("sourceUrl").GetString());
        var instructions = Assert.IsType<TextContentBlock>(Assert.Single(evidence.Content)).Text;
        Assert.StartsWith(Source.Instructions, instructions);
        Assert.Contains("only when the user explicitly requests saving", instructions);
        Assert.DoesNotContain("index_", instructions);
        Assert.Equal(Source.Template, evidence.StructuredContent.Value.GetProperty("dossierTemplate").GetString());
        Assert.Equal(0L, await CountAsync(database));
        CallToolResult catalog = await fixture.Client.CallToolAsync("index_catalog");
        Assert.Equal(folderId, catalog.StructuredContent!.Value.GetProperty("folders")[0].GetProperty("id").GetGuid());
        CallToolResult saved = await fixture.Client.CallToolAsync("index_upload", Arguments(folderId));
        Assert.NotEqual(true, saved.IsError);
        JsonElement receipt = saved.StructuredContent!.Value.GetProperty("receipt");
        var documentId = receipt.GetProperty("documentId").GetString()!;
        CallToolResult refreshed = await fixture.Client.CallToolAsync("index_catalog");
        JsonElement metadata = Assert.Single(refreshed.StructuredContent!.Value.GetProperty("documents").EnumerateArray());
        Assert.Matches("^[0123456789abcdefghjkmnpqrstvwxyz]{8}$", documentId);
        Assert.Equal("Checkout", metadata.GetProperty("title").GetString());
        Assert.Equal("Work item dossier", metadata.GetProperty("description").GetString());
        var markdown = new IndexTestApplication(new IndexTestStore(database, new SqliteWorkspaceCatalogQueryService(database))).Documents.ReadMarkdown(s_workspaceId, "research", documentId);
        Assert.Equal(Dossier.ReplaceLineEndings("\n"), markdown);
        Assert.Equal(Encoding.UTF8.GetByteCount(markdown), metadata.GetProperty("size").GetInt64());
        Assert.DoesNotContain("\r", markdown);
        Assert.NotEqual(Source.Markdown, markdown);
        Assert.Equal(1, source.Reads);
        Assert.Equal(1L, await CountAsync(database));

        CallToolResult duplicate = await fixture.Client.CallToolAsync("index_upload", Arguments(folderId));
        Assert.True(duplicate.IsError);
        Assert.Equal(1L, await CountAsync(database));
    }

    /// <summary>
    /// Keeps source evidence available through the production Workspace tools without enabling Index operations.
    /// </summary>
    /// <remarks>The public registration may include other Workspace tools. This case requires exactly one open_work_item tool and no Index tool, then checks the complete source response.</remarks>
    [Fact]
    public async Task WorkspaceOnly_ReturnsDossierEvidenceWithoutAdvertisingIndex()
    {
        using var directory = new TemporaryDirectory();
        (string? database, Guid _) = await PrepareAsync(directory.Path);
        await using WireFixture fixture = await WireFixture.StartAsync(new AgentModule(database, new Source(), new Authorization(), includeIndex: false));
        IList<McpClientTool> tools = await fixture.Client.ListToolsAsync();
        McpClientTool tool = Assert.Single(tools, candidate => candidate.Name == "open_work_item");
        Assert.DoesNotContain(tools, candidate => candidate.Name.StartsWith("index_", StringComparison.Ordinal));
        Assert.DoesNotContain("index_work_item_dossier_save", tool.Description);

        CallToolResult result = await fixture.Client.CallToolAsync(tool.Name, new Dictionary<string, object?> { ["workItemId"] = 42 });
        Assert.NotEqual(true, result.IsError);
        Assert.Equal(Source.Markdown, result.StructuredContent!.Value.GetProperty("markdown").GetString());
        Assert.Equal(Source.Template, result.StructuredContent.Value.GetProperty("dossierTemplate").GetString());
        var instructions = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.Contains("Return the dossier in the conversation.", instructions);
        Assert.DoesNotContain("index_catalog", instructions);
        Assert.DoesNotContain("index_work_item_dossier_save", instructions);
    }

    [Theory]
    [InlineData("workspace.read", "open_work_item")]
    [InlineData("index.read", "index_catalog")]
    [InlineData("index.write", "index_upload")]
    public async Task AgentWorkflow_EnforcesEachPermissionWithoutSavingADocument(string denied, string tool)
    {
        using var directory = new TemporaryDirectory();
        (string? database, Guid folderId) = await PrepareAsync(directory.Path);
        var source = new Source();
        await using WireFixture fixture = await WireFixture.StartAsync(new AgentModule(database, source, new Authorization { Denied = denied }));
        Dictionary<string, object?> arguments = tool switch
        {
            "open_work_item" => new Dictionary<string, object?> { ["workItemId"] = 42 },
            "index_upload" => Arguments(folderId),
            _ => new Dictionary<string, object?>()
        };
        CallToolResult result = await fixture.Client.CallToolAsync(tool, arguments);
        Assert.True(result.IsError);
        Assert.Equal(0, source.Reads);
        Assert.Equal(0L, await CountAsync(database));
    }

    [Theory]
    [InlineData("Plain text with no dossier headings.")]
    [InlineData("# Another source\n\n## Custom section\n| Different | Columns |\n| --- | --- |\n")]
    [InlineData("# Dossier: <title>\n\n## Facts\nAn incomplete source report remains valid Markdown.")]
    public async Task Upload_PreservesSourceFormattingWithoutApplyingAReportSchema(string markdown)
    {
        using var directory = new TemporaryDirectory();
        (string? database, Guid folderId) = await PrepareAsync(directory.Path);
        IndexTestApplication.IndexToolCalls tools = new IndexTestApplication(new IndexTestStore(database, new SqliteWorkspaceCatalogQueryService(database))).Tools(new Authorization());
        CallToolResult saved = tools.Upload(Guid.NewGuid(), s_workspaceId, "research", folderId, "report.md",
            Encode(markdown), null, null, CancellationToken.None);
        Assert.NotEqual(true, saved.IsError);
        var id = saved.StructuredContent!.Value.GetProperty("receipt").GetProperty("documentId").GetString()!;
        Assert.Equal(markdown, tools.Read(s_workspaceId, "research", id).StructuredContent!.Value.GetProperty("markdown").GetString());
        Assert.Equal(1L, await CountAsync(database));
    }

    [Theory]
    [InlineData("workspace")]
    [InlineData("index")]
    [InlineData("folder")]
    [InlineData("filename")]
    [InlineData("utf8")]
    [InlineData("size")]
    public async Task Upload_RejectsInvalidDestinationNamesEncodingAndOversizedBodies(string defect)
    {
        using var directory = new TemporaryDirectory();
        (string? database, Guid folderId) = await PrepareAsync(directory.Path);
        var contentBase64 = defect switch
        {
            "utf8" => "/w==",
            "size" => Convert.ToBase64String(new byte[10 * 1024 * 1024 + 1]),
            _ => Encode(Dossier)
        };
        CallToolResult result = new IndexTestApplication(new IndexTestStore(database, new SqliteWorkspaceCatalogQueryService(database))).Tools(new Authorization()).Upload(Guid.NewGuid(),
            defect == "workspace" ? Guid.NewGuid() : s_workspaceId, defect == "index" ? "other" : "research",
            defect == "folder" ? Guid.NewGuid() : folderId, defect == "filename" ? "../work-item-42.md" : "work-item-42.md",
            contentBase64, null, null, CancellationToken.None);
        Assert.True(result.IsError);
        Assert.Equal(0L, await CountAsync(database));
    }

    [Fact]
    public async Task Upload_CancellationAndPayloadFailureLeaveNoPartialDocument()
    {
        using var directory = new TemporaryDirectory();
        (string? database, Guid folderId) = await PrepareAsync(directory.Path);
        IndexTestApplication.IndexToolCalls tools = new IndexTestApplication(new IndexTestStore(database, new SqliteWorkspaceCatalogQueryService(database))).Tools(new Authorization());
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => tools.Upload(Guid.NewGuid(),
            s_workspaceId, "research", folderId, "work-item-42.md", Encode(Dossier), null, null, cancellation.Token));
        Assert.Equal(0L, await CountAsync(database));
        await SqlAsync(database, "CREATE TRIGGER FailDossier BEFORE INSERT ON IndexDocumentPayloads BEGIN SELECT RAISE(ABORT, 'test rollback'); END;");
        CallToolResult failed = tools.Upload(Guid.NewGuid(), s_workspaceId, "research", folderId, "work-item-42.md", Encode(Dossier), null, null, CancellationToken.None);
        Assert.True(failed.IsError);
        Assert.Equal(0L, await CountAsync(database));
    }

    [Theory]
    [InlineData(null, "report")]
    [InlineData("Chosen report title", "Chosen report title")]
    public async Task Upload_UsesExplicitMetadataOrTheFilenameInsteadOfParsingSourceHeadings(string? title, string expected)
    {
        using var directory = new TemporaryDirectory();
        (string? database, Guid folderId) = await PrepareAsync(directory.Path);
        IndexTestApplication.IndexToolCalls tools = new IndexTestApplication(new IndexTestStore(database, new SqliteWorkspaceCatalogQueryService(database))).Tools(new Authorization());
        CallToolResult result = tools.Upload(Guid.NewGuid(), s_workspaceId, "research", folderId, "report.md",
            Encode(Dossier), title, null, CancellationToken.None);
        Assert.NotEqual(true, result.IsError);
        Assert.True(result.StructuredContent!.Value.GetProperty("created").GetBoolean());
        JsonElement metadata = Assert.Single(tools.Catalog().StructuredContent!.Value.GetProperty("documents").EnumerateArray());
        Assert.Equal(expected, metadata.GetProperty("title").GetString());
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
        await EpicDatabaseMigrator.ApplyAsync(database);
        await SqlAsync(database, """
            INSERT INTO Workspaces (WorkspaceId, OrganizationId, Code, Name) VALUES
            ('10000000-0000-0000-0000-000000000001', '20000000-0000-0000-0000-000000000001', 'team', 'Team');
            """);
        var documents = new IndexTestApplication(new IndexTestStore(database, new SqliteWorkspaceCatalogQueryService(database)));
        documents.Catalogs.CreateIndex(s_workspaceId, "research", "Research", "", CancellationToken.None);
        return (database, documents.Catalogs.CreateFolder(s_workspaceId, "research", "Work items").Id);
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
        public Task<WorkItemReportDto> GenerateReportAsync(int workItemId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Assert.Equal(42, workItemId);
            Reads++;
            return Task.FromResult(new WorkItemReportDto(42, "Checkout", SourceUrl, Markdown, Template, Instructions));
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
            services.AddSingleton<IndexSummaries>();
            services.AddSingleton<IndexDossiers>();
            services.AddSingleton<IndexDocuments>();
            services.AddSingleton(new WorkItemReports(source));
            services.AddSingleton<ICapabilityAuthorization>(authorization);
        }
        public void ConfigureMcp(IMcpServerBuilder server)
        {
            new WorkspaceModule().ConfigureMcp(server);
            if (includeIndex)
            {
                new IndexModule().ConfigureMcp(server);
            }
        }
        public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken) =>
            IndexSqlRegistration.VerifySchemaAsync(database, cancellationToken);
    }
}
