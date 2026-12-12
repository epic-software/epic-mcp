using System.Text.Json;
using Epic.Database.Migrations;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Modules.Index;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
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
        IndexTestApplication app = await ArrangeAsync(cancellationToken);
        await using InMemoryMcpSession session = await StartSessionAsync(app, new CapabilityAuthorization(null), cancellationToken);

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
        IndexTestApplication app = await ArrangeAsync(cancellationToken);
        IndexTestApplication.IndexToolCalls tools = app.Tools(new CapabilityAuthorization(null), cancellationToken);
        Guid folder = (await tools.CallAsync("index_folder_create", new { workspaceId = s_workspace, shortKey = Index, name = "Sources" }))
            .StructuredContent!.Value.GetProperty("id").GetGuid();
        string document = (await tools.CallAsync("index_upload", new
        {
            uploadId = Guid.NewGuid(),
            workspaceId = s_workspace,
            shortKey = Index,
            folderId = folder,
            fileName = "Notes.md",
            contentText = "# Notes\n" + new string('n', TextWindow.DefaultLimit)
        })).StructuredContent!.Value.GetProperty("receipt").GetProperty("documentId").GetString()!;
        string uri = $"epic://index/{s_workspace:D}/{Index}/documents/{document}";
        await using InMemoryMcpSession session = await StartSessionAsync(app, new CapabilityAuthorization(null), cancellationToken);
        await using InMemoryMcpSession denied = await StartSessionAsync(app, new CapabilityAuthorization("index.write"), cancellationToken);

        // Act
        IList<McpClientResourceTemplate> templates = await session.Client.ListResourceTemplatesAsync(cancellationToken: cancellationToken);
        ReadResourceResult actual = await session.Client.ReadResourceAsync(uri, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(templates.Select(template => template.UriTemplate)).IsEquivalentTo(
            ["epic://index/{workspaceId}/{shortKey}/documents/{documentId}", "epic://index/{workspaceId}/{shortKey}/dossiers/{dossierId}"]);
        TextResourceContents contents = await Assert.That(actual.Contents.OfType<TextResourceContents>()).HasSingleItem();
        JsonElement expected = (await tools.CallAsync("index_document_read", new { workspaceId = s_workspace, shortKey = Index, documentId = document })).StructuredContent!.Value;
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
        IndexTestApplication app = await ArrangeAsync(cancellationToken);
        IndexTestApplication.IndexToolCalls tools = app.Tools(new CapabilityAuthorization(null), cancellationToken);
        var draft = new DossierDraft(Guid.NewGuid(), Guid.NewGuid(), null, "Dossier", "", "Summary",
            new DossierPageDraft(Guid.NewGuid(), "Main", new string('d', TextWindow.DefaultLimit + 1)), [], [], []);
        CallToolResult saved = await tools.CallAsync("index_dossier_save", new { workspaceId = s_workspace, shortKey = Index, draft }, cancellationToken);
        await Assert.That(saved.IsError == true).IsFalse().Because(string.Join(" ", saved.Content.OfType<TextContentBlock>().Select(block => block.Text)));
        string uri = $"epic://index/{s_workspace:D}/{Index}/dossiers/{draft.DossierId:D}";
        await using InMemoryMcpSession session = await StartSessionAsync(app, new CapabilityAuthorization(null), cancellationToken);
        await using InMemoryMcpSession denied = await StartSessionAsync(app, new CapabilityAuthorization("index.write"), cancellationToken);

        ReadResourceResult actual = await session.Client.ReadResourceAsync(uri, cancellationToken: cancellationToken);

        TextResourceContents contents = await Assert.That(actual.Contents.OfType<TextResourceContents>()).HasSingleItem();
        JsonElement expected = (await tools.CallAsync("index_dossier_read", new { workspaceId = s_workspace, shortKey = Index, dossierId = draft.DossierId }, cancellationToken))
            .StructuredContent!.Value;
        using var resourceJson = JsonDocument.Parse(contents.Text);
        await Assert.That(JsonElement.DeepEquals(resourceJson.RootElement, expected)).IsTrue();
        await Assert.That(resourceJson.RootElement.EnumerateObject().First().Name).IsEqualTo("dataNotice");
        await Assert.That(resourceJson.RootElement.GetProperty("mainPage").GetProperty("window").GetProperty("nextOffset").ValueKind)
            .IsEqualTo(JsonValueKind.Number);
        await Assert.That(async () => await denied.Client.ReadResourceAsync(uri, cancellationToken: cancellationToken)).Throws<McpException>();
    }

    private Task<IndexTestApplication> ArrangeAsync(CancellationToken cancellationToken) =>
        IndexTestApplication.CreateAsync(Database, s_workspace, "prompts", "Prompts", Index, cancellationToken);

    private static string Text(GetPromptResult result) =>
        string.Join("\n", result.Messages.Select(message => message.Content).OfType<TextContentBlock>().Select(block => block.Text));

    private static Task<InMemoryMcpSession> StartSessionAsync(IndexTestApplication app, ICapabilityAuthorization authorization,
        CancellationToken cancellationToken) =>
        InMemoryMcpSession.StartAsync(new IndexModule(), services => app.RegisterServices(services, authorization), cancellationToken);
}
