using System.IO.Pipelines;
using System.Text.Json;
using Epic.Database.Migrations;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Modules.Index;
using Epic.Modules.Index.Composition;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests;

/// <summary>
/// Lists and uses the Index prompts and resource templates over the wire, as a client does.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class IndexPromptResourceTests : IDisposable
{
    private const string Index = "research";
    private static readonly Guid s_workspace = new("40000000-0000-0000-0000-0000000000ac");
    private readonly TemporaryDirectory _directory = new();

    private string Database => Path.Combine(_directory.Path, "epic.db");

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// Each Index prompt has a title, a description and a description per argument, and its instructions name the
    /// tools of the workflow and quote what the person typed.
    /// </summary>
    /// <param name="cancellationToken">Cancels the session when the test run stops.</param>
    [Test]
    public async Task Prompts_ListedAndRendered_NameTheirToolsAndArguments(CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication app = await ArrangeAsync();
        await using Session session = await Session.StartAsync(app, new CapabilityAuthorization(null), cancellationToken);

        // Act
        IList<McpClientPrompt> prompts = await session.Client.ListPromptsAsync(cancellationToken: cancellationToken);
        GetPromptResult summary = await session.Client.GetPromptAsync("index_summarize_document",
            new Dictionary<string, object?> { ["document"] = "Release notes" }, cancellationToken: cancellationToken);
        GetPromptResult dossier = await session.Client.GetPromptAsync("index_author_dossier",
            new Dictionary<string, object?> { ["workItemId"] = "42", ["index"] = Index }, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(prompts.Select(prompt => prompt.Name)).IsEquivalentTo(["index_author_dossier", "index_summarize_document"]);
        foreach (Prompt prompt in prompts.Select(prompt => prompt.ProtocolPrompt))
        {
            await Assert.That(prompt.Title).IsNotNull().And.IsNotEmpty();
            await Assert.That(prompt.Description).IsNotNull().And.IsNotEmpty();
            await Assert.That(prompt.Arguments!.All(argument => !string.IsNullOrWhiteSpace(argument.Description))).IsTrue();
        }

        string summaryText = Text(summary);
        await Assert.That(summaryText).Contains("\"Release notes\"").And.Contains("index_document_read").And.Contains("nextOffset");
        string dossierText = Text(dossier);
        await Assert.That(dossierText).Contains("workspace_work_item_read").And.Contains("index_upload").And.Contains("index_dossier_save")
            .And.Contains("\"42\"").And.Contains("\"research\"");
    }

    /// <summary>
    /// A document template returns the JSON the document read tool returns, and refuses a caller without read access.
    /// </summary>
    /// <param name="cancellationToken">Cancels the session when the test run stops.</param>
    [Test]
    public async Task DocumentTemplate_Read_ReturnsTheReadToolJsonAndDemandsReadAccess(CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication app = await ArrangeAsync();
        IndexTestApplication.IndexToolCalls tools = app.Tools(new CapabilityAuthorization(null));
        Guid folder = tools.Call("index_folder_create", new { workspaceId = s_workspace, shortKey = Index, name = "Sources" })
            .StructuredContent!.Value.GetProperty("id").GetGuid();
        string document = tools.Call("index_upload", new
        {
            uploadId = Guid.NewGuid(),
            workspaceId = s_workspace,
            shortKey = Index,
            folderId = folder,
            fileName = "Notes.md",
            contentText = "# Notes\n" + new string('n', TextWindow.DefaultLimit)
        }).StructuredContent!.Value.GetProperty("receipt").GetProperty("documentId").GetString()!;
        string uri = $"epic://index/{s_workspace:D}/{Index}/documents/{document}";
        await using Session session = await Session.StartAsync(app, new CapabilityAuthorization(null), cancellationToken);
        await using Session denied = await Session.StartAsync(app, new CapabilityAuthorization("index.write"), cancellationToken);

        // Act
        IList<McpClientResourceTemplate> templates = await session.Client.ListResourceTemplatesAsync(cancellationToken: cancellationToken);
        ReadResourceResult actual = await session.Client.ReadResourceAsync(uri, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(templates.Select(template => template.UriTemplate)).IsEquivalentTo(
            ["epic://index/{workspaceId}/{shortKey}/documents/{documentId}", "epic://index/{workspaceId}/{shortKey}/dossiers/{dossierId}"]);
        TextResourceContents contents = await Assert.That(actual.Contents.OfType<TextResourceContents>()).HasSingleItem();
        JsonElement expected = tools.Call("index_document_read", new { workspaceId = s_workspace, shortKey = Index, documentId = document }).StructuredContent!.Value;
        using var resourceJson = JsonDocument.Parse(contents.Text);
        await Assert.That(JsonElement.DeepEquals(resourceJson.RootElement, expected)).IsTrue();
        await Assert.That(resourceJson.RootElement.EnumerateObject().First().Name).IsEqualTo("dataNotice");
        await Assert.That(resourceJson.RootElement.GetProperty("window").GetProperty("nextOffset").ValueKind).IsEqualTo(JsonValueKind.Number);
        await Assert.That(async () => await denied.Client.ReadResourceAsync(uri, cancellationToken: cancellationToken)).Throws<McpException>();
    }

    /// <summary>
    /// A dossier resource has the same current revision, leading notice and text window as the tool.
    /// </summary>
    /// <param name="cancellationToken">Cancels the session when the test run stops.</param>
    [Test]
    public async Task DossierTemplate_Read_ReturnsTheReadToolJsonAndDemandsReadAccess(CancellationToken cancellationToken)
    {
        IndexTestApplication app = await ArrangeAsync();
        IndexTestApplication.IndexToolCalls tools = app.Tools(new CapabilityAuthorization(null));
        var draft = new DossierDraft(Guid.NewGuid(), Guid.NewGuid(), null, "Dossier", "", "Summary",
            new DossierPageDraft(Guid.NewGuid(), "Main", new string('d', TextWindow.DefaultLimit + 1)), [], [], []);
        CallToolResult saved = tools.Call("index_dossier_save", new { workspaceId = s_workspace, shortKey = Index, draft }, cancellationToken);
        await Assert.That(saved.IsError == true).IsFalse().Because(string.Join(" ", saved.Content.OfType<TextContentBlock>().Select(block => block.Text)));
        string uri = $"epic://index/{s_workspace:D}/{Index}/dossiers/{draft.DossierId:D}";
        await using Session session = await Session.StartAsync(app, new CapabilityAuthorization(null), cancellationToken);
        await using Session denied = await Session.StartAsync(app, new CapabilityAuthorization("index.write"), cancellationToken);

        ReadResourceResult actual = await session.Client.ReadResourceAsync(uri, cancellationToken: cancellationToken);

        TextResourceContents contents = await Assert.That(actual.Contents.OfType<TextResourceContents>()).HasSingleItem();
        JsonElement expected = tools.Call("index_dossier_read", new { workspaceId = s_workspace, shortKey = Index, dossierId = draft.DossierId }, cancellationToken)
            .StructuredContent!.Value;
        using var resourceJson = JsonDocument.Parse(contents.Text);
        await Assert.That(JsonElement.DeepEquals(resourceJson.RootElement, expected)).IsTrue();
        await Assert.That(resourceJson.RootElement.EnumerateObject().First().Name).IsEqualTo("dataNotice");
        await Assert.That(resourceJson.RootElement.GetProperty("mainPage").GetProperty("window").GetProperty("nextOffset").ValueKind)
            .IsEqualTo(JsonValueKind.Number);
        await Assert.That(async () => await denied.Client.ReadResourceAsync(uri, cancellationToken: cancellationToken)).Throws<McpException>();
    }

    /// <summary>
    /// A read of what does not exist is reported as a resource that is not found, with the code of invalid
    /// parameters. A read that is refused keeps the code that the SDK gives an exception that names none.
    /// </summary>
    /// <param name="cancellationToken">Cancels the session when the test run stops.</param>
    [Test]
    public async Task Templates_ReadOfWhatDoesNotExist_IsReportedAsInvalidParameters(CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication app = await ArrangeAsync();
        await using Session session = await Session.StartAsync(app, new CapabilityAuthorization(null), cancellationToken);
        await using Session denied = await Session.StartAsync(app, new CapabilityAuthorization("index.write"), cancellationToken);
        string inNoWorkspace = $"epic://index/{Guid.NewGuid():D}/{Index}/dossiers/{Guid.NewGuid():D}";
        string inNoIndex = $"epic://index/{s_workspace:D}/absent/dossiers/{Guid.NewGuid():D}";
        string noDossier = $"epic://index/{s_workspace:D}/{Index}/dossiers/{Guid.NewGuid():D}";

        // Act
        McpErrorCode unregistered = await CodeOfAsync(session, inNoWorkspace, cancellationToken);
        McpErrorCode absentIndex = await CodeOfAsync(session, inNoIndex, cancellationToken);
        McpErrorCode absentDossier = await CodeOfAsync(session, noDossier, cancellationToken);
        McpErrorCode refused = await CodeOfAsync(denied, noDossier, cancellationToken);

        // Assert
        await Assert.That((unregistered, absentIndex, absentDossier))
            .IsEqualTo((McpErrorCode.InvalidParams, McpErrorCode.InvalidParams, McpErrorCode.InvalidParams));
        await Assert.That(refused).IsEqualTo(McpErrorCode.InternalError);
    }

    private static async Task<McpErrorCode> CodeOfAsync(Session session, string uri, CancellationToken cancellationToken)
    {
        Func<Task> read = () => session.Client.ReadResourceAsync(uri, cancellationToken: cancellationToken).AsTask();
        return (await Assert.That(read).ThrowsExactly<McpProtocolException>())!.ErrorCode;
    }

    private async Task<IndexTestApplication> ArrangeAsync()
    {
        await Epic.Testing.TestDatabase.CreateAsync(Database);
        await using (EpicDbContext db = EpicDbContextFactory.Create(Database))
        {
            db.InsertWorkspace(s_workspace.ToString("D"), WorkspaceCatalogScope.OrganizationId.ToString("D"), "prompts", "Prompts");
        }

        var store = new IndexTestStore(Database, new SqliteWorkspaceCatalogQueryService(Database));
        await store.CreateIndexAsync(new KnowledgeIndex(s_workspace, Index, "Research", ""), CancellationToken.None);
        return new IndexTestApplication(store);
    }

    private static string Text(GetPromptResult result) =>
        string.Join("\n", result.Messages.Select(message => message.Content).OfType<TextContentBlock>().Select(block => block.Text));

    // An in-memory server with the Index module and a client connected to it.
    private sealed class Session(IHost host, McpClient client) : IAsyncDisposable
    {
        internal McpClient Client => client;

        internal static async Task<Session> StartAsync(IndexTestApplication app, ICapabilityAuthorization authorization, CancellationToken cancellationToken)
        {
            var input = new Pipe();
            var output = new Pipe();
            HostApplicationBuilder builder = Host.CreateApplicationBuilder();
            builder.Logging.ClearProviders();
            IMcpServerBuilder mcp = builder.Services.AddMcpServer().WithStreamServerTransport(input.Reader.AsStream(), output.Writer.AsStream())
                .WithToolBoundary();
            builder.Services.AddSingleton<IIndexCatalogs>(app.Catalogs).AddSingleton<IIndexAccess>(app.Catalogs)
                .AddSingleton<IIndexDocuments>(app.Documents).AddSingleton(app.Summaries).AddSingleton<IIndexDossiers>(app.Dossiers)
                .AddSingleton(authorization);
            LocalIndexModule.Create(Epic.Testing.NoDatabase.Path).ConfigureMcp(mcp);
            IHost host = builder.Build();
            await host.StartAsync(cancellationToken);
            McpClient client = await McpClient.CreateAsync(new StreamClientTransport(input.Writer.AsStream(), output.Reader.AsStream()),
                cancellationToken: cancellationToken);
            return new Session(host, client);
        }

        public async ValueTask DisposeAsync()
        {
            await client.DisposeAsync();
            await host.StopAsync(CancellationToken.None);
            host.Dispose();
        }
    }
}
