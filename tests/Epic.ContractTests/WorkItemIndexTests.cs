using System.Text;
using Epic.Contracts;
using Epic.Contracts.Dossiers;
using Epic.Domain;
using Epic.Infra.Sql;
using Epic.Labs.Index;
using Epic.Labs.Workspace;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Ports;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Epic.ContractTests;

[Trait("Requirement", "ado-work-item-index-document")]
public sealed class WorkItemIndexTests
{
    private static readonly Guid WorkspaceId = new("10000000-0000-0000-0000-000000000001");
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
    public async Task AgentWorkflow_AdvertisesFunctionsReadsEvidenceAndPersistsDossierAsDocumentBody()
    {
        using var directory = new TemporaryDirectory();
        var (database, folderId) = await PrepareAsync(directory.Path);
        var source = new Source();
        await using var fixture = await WireFixture.StartAsync(new AgentModule(database, source, new Authorization()));
        var tools = await fixture.Client.ListToolsAsync();
        Assert.Null(Assert.Single(tools, tool => tool.Name == "open_work_item").ProtocolTool.Meta?["ui"]);
        Assert.Null(Assert.Single(tools, tool => tool.Name == "index_work_item_dossier_save").ProtocolTool.Meta?["ui"]);
        var catalogTool = Assert.Single(tools, tool => tool.Name == "index_catalog");
        Assert.Equal("ui://epic/index/app.html", catalogTool.ProtocolTool.Meta?["ui"]?["resourceUri"]?.GetValue<string>());
        Assert.Contains(new WorkspaceModule().Features, feature => feature.Name == "open_work_item");
        Assert.Contains(new IndexModule().Features, feature => feature.Name == "index_work_item_dossier_save");

        var evidence = await fixture.Client.CallToolAsync("open_work_item", new Dictionary<string, object?> { ["workItemId"] = 42 });
        Assert.NotEqual(true, evidence.IsError);
        Assert.Equal(Source.Markdown, evidence.StructuredContent!.Value.GetProperty("markdown").GetString());
        Assert.Equal(SourceUrl, evidence.StructuredContent.Value.GetProperty("sourceUrl").GetString());
        var instructions = Assert.IsType<TextContentBlock>(Assert.Single(evidence.Content)).Text;
        Assert.Contains("index_catalog", instructions);
        Assert.Contains("index_work_item_dossier_save", instructions);
        var template = evidence.StructuredContent.Value.GetProperty("dossierTemplate").GetString()!;
        Assert.StartsWith("# Dossier: <title>\r\n", template);
        Assert.Contains("# Requirements\r\n| Id | Claim | Value | Valid for | Page | Sourced? |", template);
        Assert.Contains("| Name | Role and organization | What they did or said |", template);
        Assert.Contains("| Holder | Position | Page |", template);

        var catalog = await fixture.Client.CallToolAsync("index_catalog");
        Assert.Equal(folderId, catalog.StructuredContent!.Value.GetProperty("folders")[0].GetProperty("id").GetGuid());
        var saved = await fixture.Client.CallToolAsync("index_work_item_dossier_save", Arguments(folderId));
        Assert.NotEqual(true, saved.IsError);
        var metadata = saved.StructuredContent!.Value;
        var documentId = metadata.GetProperty("id").GetString()!;
        Assert.Matches("^[0123456789abcdefghjkmnpqrstvwxyz]{8}$", documentId);
        Assert.Equal("Checkout", metadata.GetProperty("title").GetString());
        Assert.Equal("Work item dossier", metadata.GetProperty("description").GetString());
        var markdown = new IndexDocuments(new IndexStore(database)).ReadMarkdown(WorkspaceId, "research", documentId);
        Assert.Equal(Dossier.ReplaceLineEndings("\r\n"), markdown);
        Assert.Equal(Encoding.UTF8.GetByteCount(markdown), metadata.GetProperty("size").GetInt64());
        Assert.DoesNotMatch(@"(?<!\r)\n|\r(?!\n)", markdown);
        Assert.NotEqual(Source.Markdown, markdown);
        Assert.Equal(1, source.Reads);
        Assert.Equal(1L, await CountAsync(database));

        var duplicate = await fixture.Client.CallToolAsync("index_work_item_dossier_save", Arguments(folderId));
        Assert.True(duplicate.IsError);
        Assert.Equal(1L, await CountAsync(database));
    }

    [Fact]
    public async Task WorkspaceOnly_ReturnsDossierEvidenceWithoutAdvertisingIndex()
    {
        using var directory = new TemporaryDirectory();
        var (database, _) = await PrepareAsync(directory.Path);
        await using var fixture = await WireFixture.StartAsync(new AgentModule(database, new Source(), new Authorization(), includeIndex: false));
        var tool = Assert.Single(await fixture.Client.ListToolsAsync());
        Assert.Equal("open_work_item", tool.Name);
        Assert.DoesNotContain("index_work_item_dossier_save", tool.Description);

        var result = await fixture.Client.CallToolAsync(tool.Name, new Dictionary<string, object?> { ["workItemId"] = 42 });
        Assert.NotEqual(true, result.IsError);
        Assert.Equal(Source.Markdown, result.StructuredContent!.Value.GetProperty("markdown").GetString());
        Assert.Equal(WorkItemDossierSchema.Template, result.StructuredContent.Value.GetProperty("dossierTemplate").GetString());
        var instructions = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.Contains("Return the dossier in the conversation.", instructions);
        Assert.DoesNotContain("index_catalog", instructions);
        Assert.DoesNotContain("index_work_item_dossier_save", instructions);
    }

    [Theory]
    [InlineData("workspace.read", "open_work_item")]
    [InlineData("index.read", "index_catalog")]
    [InlineData("index.write", "index_work_item_dossier_save")]
    public async Task AgentWorkflow_EnforcesEachPermissionWithoutSavingADocument(string denied, string tool)
    {
        using var directory = new TemporaryDirectory();
        var (database, folderId) = await PrepareAsync(directory.Path);
        var source = new Source();
        await using var fixture = await WireFixture.StartAsync(new AgentModule(database, source, new Authorization { Denied = denied }));
        var arguments = tool switch
        {
            "open_work_item" => new Dictionary<string, object?> { ["workItemId"] = 42 },
            "index_work_item_dossier_save" => Arguments(folderId),
            _ => new Dictionary<string, object?>()
        };
        var result = await fixture.Client.CallToolAsync(tool, arguments);
        Assert.True(result.IsError);
        Assert.Equal(0, source.Reads);
        Assert.Equal(0L, await CountAsync(database));
    }

    [Theory]
    [InlineData("heading")]
    [InlineData("section")]
    [InlineData("order")]
    [InlineData("columns")]
    [InlineData("separator")]
    [InlineData("row")]
    [InlineData("summary")]
    [InlineData("placeholder")]
    public async Task Save_RejectsMalformedDossierBeforeWritingMetadataOrPayload(string defect)
    {
        using var directory = new TemporaryDirectory();
        var (database, folderId) = await PrepareAsync(directory.Path);
        var markdown = defect switch
        {
            "heading" => Dossier.Replace("# Dossier: Checkout", "# Checkout", StringComparison.Ordinal),
            "section" => Dossier.Replace("# Requirements", "## Requirements", StringComparison.Ordinal),
            "order" => Dossier.Replace("## Facts", "## Opinions", StringComparison.Ordinal),
            "columns" => Dossier.Replace("| Valid for |", "| Scope |", StringComparison.Ordinal),
            "separator" => Dossier.Replace("| --- |", "| -- |", StringComparison.Ordinal),
            "row" => Dossier.Replace("| F1 | Work item state |", "| F1 |", StringComparison.Ordinal),
            "summary" => Dossier.Replace("Story 42 requires accepting valid orders. Test case 43 describes coverage; no execution result was supplied.", "", StringComparison.Ordinal),
            _ => Dossier.Replace("# Dossier: Checkout", "# Dossier: <title>", StringComparison.Ordinal)
        };
        var result = new IndexTools(new IndexDocuments(new IndexStore(database)), new Authorization()).SaveWorkItemDossier(
            WorkspaceId, "research", folderId, "work-item-42.md", markdown, CancellationToken.None);
        Assert.True(result.IsError);
        Assert.Contains("dossier template", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
        Assert.Equal(0L, await CountAsync(database));
    }

    [Theory]
    [InlineData("workspace")]
    [InlineData("index")]
    [InlineData("folder")]
    [InlineData("filename")]
    [InlineData("utf8")]
    [InlineData("size")]
    public async Task Save_RejectsInvalidDestinationNamesEncodingAndOversizedBodies(string defect)
    {
        using var directory = new TemporaryDirectory();
        var (database, folderId) = await PrepareAsync(directory.Path);
        var markdown = defect switch { "utf8" => Dossier + "\uD800", "size" => new string('x', 10 * 1024 * 1024 + 1), _ => Dossier };
        var result = new IndexTools(new IndexDocuments(new IndexStore(database)), new Authorization()).SaveWorkItemDossier(
            defect == "workspace" ? Guid.NewGuid() : WorkspaceId, defect == "index" ? "other" : "research",
            defect == "folder" ? Guid.NewGuid() : folderId, defect == "filename" ? "../work-item-42.md" : "work-item-42.md",
            markdown, CancellationToken.None);
        Assert.True(result.IsError);
        Assert.Equal(0L, await CountAsync(database));
    }

    [Fact]
    public async Task Save_CancellationAndPayloadFailureLeaveNoPartialDocument()
    {
        using var directory = new TemporaryDirectory();
        var (database, folderId) = await PrepareAsync(directory.Path);
        var tools = new IndexTools(new IndexDocuments(new IndexStore(database)), new Authorization());
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => tools.SaveWorkItemDossier(
            WorkspaceId, "research", folderId, "work-item-42.md", Dossier, cancellation.Token));
        Assert.Equal(0L, await CountAsync(database));
        await SqlAsync(database, "CREATE TRIGGER FailDossier BEFORE INSERT ON IndexDocumentPayloads BEGIN SELECT RAISE(ABORT, 'test rollback'); END;");
        var failed = tools.SaveWorkItemDossier(WorkspaceId, "research", folderId, "work-item-42.md", Dossier, CancellationToken.None);
        Assert.True(failed.IsError);
        Assert.Equal(0L, await CountAsync(database));
    }

    [Fact]
    public async Task Save_AcceptsEmptyEvidenceTablesAndEscapedPipes()
    {
        using var directory = new TemporaryDirectory();
        var (database, folderId) = await PrepareAsync(directory.Path);
        var markdown = WorkItemDossierSchema.Template.Replace("<title>", "Unspecified work", StringComparison.Ordinal)
            .Replace("## Executive summary", "## Executive summary\r\nNo requirements or attributed statements were supplied.", StringComparison.Ordinal);
        var tools = new IndexTools(new IndexDocuments(new IndexStore(database)), new Authorization());
        Assert.NotEqual(true, tools.SaveWorkItemDossier(WorkspaceId, "research", folderId, "empty.md", markdown, CancellationToken.None).IsError);
        Assert.NotEqual(true, tools.SaveWorkItemDossier(WorkspaceId, "research", folderId, "escaped.md",
            Dossier.Replace("Work item state", "Work item \\| state", StringComparison.Ordinal), CancellationToken.None).IsError);
        Assert.Equal(2L, await CountAsync(database));
    }

    private static Dictionary<string, object?> Arguments(Guid folderId) => new()
    {
        ["workspaceId"] = WorkspaceId, ["shortKey"] = "research", ["folderId"] = folderId,
        ["fileName"] = "work-item-42.md", ["markdown"] = Dossier.ReplaceLineEndings("\n"), ["description"] = "Work item dossier"
    };

    private static async Task<(string Database, Guid FolderId)> PrepareAsync(string directory)
    {
        var database = Path.Combine(directory, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(database);
        await SqlAsync(database, """
            INSERT INTO Workspaces (WorkspaceId, OrganizationId, Code, Name) VALUES
            ('10000000-0000-0000-0000-000000000001', '20000000-0000-0000-0000-000000000001', 'team', 'Team');
            """);
        var documents = new IndexDocuments(new IndexStore(database));
        documents.CreateIndex(WorkspaceId, "research", "Research", "", CancellationToken.None);
        return (database, documents.CreateFolder(WorkspaceId, "research", "Work items").Id);
    }

    private static async Task SqlAsync(string database, string sql)
    {
        await using var db = new SqliteConnection(EpicDatabase.ConnectionString(database));
        await db.OpenAsync();
        await using var command = db.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<long> CountAsync(string database)
    {
        await using var db = new SqliteConnection(EpicDatabase.ConnectionString(database));
        await db.OpenAsync();
        await using var command = db.CreateCommand();
        command.CommandText = "SELECT count(*) FROM IndexDocuments";
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private sealed class Source : IWorkItemReportSource
    {
        internal const string Markdown = "# User Story 42: Checkout\r\nState: Active\r\nAccept valid orders.\r\n## Test Case 43\r\n1. Place an order.\r\n";
        internal int Reads { get; private set; }
        public Task<WorkItemReport> ReadAsync(int workItemId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Assert.Equal(42, workItemId);
            Reads++;
            return Task.FromResult(new WorkItemReport(42, "Checkout", SourceUrl, Markdown));
        }
    }

    private sealed class Authorization : ICapabilityAuthorization
    {
        internal string? Denied { get; init; }
        public bool Allows(string action) => action != Denied;
        public void Demand(string action)
        {
            if (!Allows(action)) throw new UnauthorizedAccessException();
        }
    }

    private sealed class AgentModule(string database, Source source, Authorization authorization, bool includeIndex = true) : IMcpModule
    {
        public string Id => "agent-workflow";
        public IReadOnlyCollection<McpFeature> Features => [];
        public IReadOnlyCollection<ModuleCapability> Capabilities => [];
        public void ConfigureServices(IServiceCollection services)
        {
            services.AddSingleton<IIndexStore>(new IndexStore(database));
            services.AddSingleton<IndexDocuments>();
            services.AddSingleton(new WorkItemReports(source));
            services.AddSingleton<ICapabilityAuthorization>(authorization);
            var capabilities = new CapabilityRegistry(includeIndex ? [new IndexModule()] : []);
            capabilities.MarkReady();
            services.AddSingleton<ICapabilityAvailability>(capabilities);
        }
        public void ConfigureMcp(IMcpServerBuilder server)
        {
            server.WithTools<WorkItemTools>();
            if (includeIndex) IndexToolSurface.Register(server);
        }
        public ValueTask InitializeAsync(IServiceProvider services, CancellationToken cancellationToken) =>
            EpicDatabaseMigrator.VerifyAsync(database, EpicDatabaseFeature.Index, cancellationToken);
    }
}
