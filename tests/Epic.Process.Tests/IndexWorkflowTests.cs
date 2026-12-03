using System.Text;
using System.Text.Json;
using Epic.Testing;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.Process.Tests;

[ParallelGroup("Application")]
[ClassDataSource<ApplicationHost>(Shared = SharedType.PerTestSession)]
public sealed class IndexWorkflowTests(ApplicationHost host)
{
    private McpClient Sut => host.Server.Client;

    [Test, Property("Requirement", "index-upload")]
    public async Task Upload_ReadsTheOriginalMarkdownFromItsIndex(CancellationToken cancellationToken)
    {
        // Arrange
        const string markdown = "# Release notes\nThe upload is ready.";
        var scope = new Dictionary<string, object?> { ["workspaceId"] = CatalogSeed.Workspace, ["shortKey"] = "release" };
        await Sut.CallToolAsync("index_create", new Dictionary<string, object?>(scope) { ["title"] = "Release", ["description"] = "" },
            cancellationToken: cancellationToken);
        CallToolResult folder = await Sut.CallToolAsync("index_folder_create", new Dictionary<string, object?>(scope) { ["name"] = "Notes" },
            cancellationToken: cancellationToken);
        var upload = new Dictionary<string, object?>(scope)
        {
            ["uploadId"] = Guid.NewGuid(),
            ["folderId"] = folder.StructuredContent!.Value.GetProperty("id").GetGuid(),
            ["fileName"] = "release.md",
            ["title"] = null,
            ["description"] = null,
            ["contentBase64"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(markdown))
        };

        // Act
        CallToolResult saved = await Sut.CallToolAsync("index_upload", upload, cancellationToken: cancellationToken);
        await Assert.That(saved.IsError).IsNotEqualTo(true).Because(string.Join(" ", saved.Content.OfType<TextContentBlock>().Select(block => block.Text)));
        JsonElement receipt = saved.StructuredContent!.Value.GetProperty("receipt");
        CallToolResult read = await Sut.CallToolAsync("index_document_read", new Dictionary<string, object?>(scope)
        {
            ["documentId"] = receipt.GetProperty("documentId").GetString()
        }, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(saved.StructuredContent.Value.GetProperty("created").GetBoolean()).IsTrue();
        await Assert.That(read.StructuredContent!.Value.GetProperty("markdown").GetString()).IsEqualTo(markdown);
    }

    [Test, Property("Requirement", "index-dossier-revisions")]
    public async Task EditDossier_PreservesTheEarlierRevision(CancellationToken cancellationToken)
    {
        // Arrange
        const string evidenceMarkdown = "# Evidence\nThe original instructions.\n";
        var index = new Dictionary<string, object?> { ["workspaceId"] = CatalogSeed.Workspace, ["shortKey"] = "history" };
        CallToolResult created = await Sut.CallToolAsync("index_create", new Dictionary<string, object?>(index) { ["title"] = "History", ["description"] = "" },
            cancellationToken: cancellationToken);
        await Assert.That(created.IsError).IsNotEqualTo(true);
        CallToolResult folder = await Sut.CallToolAsync("index_folder_create", new Dictionary<string, object?>(index) { ["name"] = "Sources" },
            cancellationToken: cancellationToken);
        CallToolResult upload = await Sut.CallToolAsync("index_upload", new Dictionary<string, object?>(index)
        {
            ["uploadId"] = Guid.NewGuid(),
            ["folderId"] = folder.StructuredContent!.Value.GetProperty("id").GetGuid(),
            ["fileName"] = "evidence.md",
            ["title"] = null,
            ["description"] = null,
            ["contentBase64"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(evidenceMarkdown))
        }, cancellationToken: cancellationToken);
        await Assert.That(upload.IsError).IsNotEqualTo(true);
        string documentId = upload.StructuredContent!.Value.GetProperty("receipt").GetProperty("documentId").GetString()!;
        var original = new
        {
            dossierId = Guid.NewGuid(),
            revisionId = Guid.NewGuid(),
            expectedRevisionId = (Guid?)null,
            title = "Release",
            description = "Release notes",
            executiveSummary = "First summary",
            mainPage = new { id = Guid.NewGuid(), title = "Overview", markdown = "Initial draft" },
            sourceIds = new[] { documentId },
            subpages = Array.Empty<object>(),
            statements = Array.Empty<object>()
        };
        CallToolResult first = await Sut.CallToolAsync("index_dossier_save", new Dictionary<string, object?>(index) { ["draft"] = original },
            cancellationToken: cancellationToken);
        await Assert.That(first.IsError).IsNotEqualTo(true).Because(string.Join(" ", first.Content.OfType<TextContentBlock>().Select(block => block.Text)));
        var edit = original with
        {
            revisionId = Guid.NewGuid(),
            expectedRevisionId = original.revisionId,
            executiveSummary = "Revised summary",
            sourceIds = Array.Empty<string>()
        };
        var dossier = new Dictionary<string, object?>(index) { ["dossierId"] = original.dossierId };
        var source = new Dictionary<string, object?>(dossier) { ["documentId"] = documentId };

        // Act
        CallToolResult saved = await Sut.CallToolAsync("index_dossier_save", new Dictionary<string, object?>(index) { ["draft"] = edit },
            cancellationToken: cancellationToken);
        CallToolResult previous = await Sut.CallToolAsync("index_dossier_read", new Dictionary<string, object?>(dossier) { ["revisionId"] = original.revisionId },
            cancellationToken: cancellationToken);
        CallToolResult current = await Sut.CallToolAsync("index_dossier_read", dossier, cancellationToken: cancellationToken);
        CallToolResult retainedSource = await Sut.CallToolAsync("index_dossier_source_read",
            new Dictionary<string, object?>(source) { ["revisionId"] = original.revisionId }, cancellationToken: cancellationToken);
        CallToolResult removedSource = await Sut.CallToolAsync("index_dossier_source_read",
            new Dictionary<string, object?>(source) { ["revisionId"] = edit.revisionId }, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(saved.IsError).IsNotEqualTo(true).Because(string.Join(" ", saved.Content.OfType<TextContentBlock>().Select(block => block.Text)));
        await Assert.That(previous.StructuredContent!.Value.GetProperty("executiveSummary").GetString()).IsEqualTo("First summary");
        await Assert.That(current.StructuredContent!.Value.GetProperty("executiveSummary").GetString()).IsEqualTo("Revised summary");
        await Assert.That(retainedSource.StructuredContent!.Value.GetProperty("markdown").GetString()).IsEqualTo(evidenceMarkdown);
        await Assert.That(removedSource.IsError).IsTrue();
        await Assert.That(removedSource.Content.OfType<TextContentBlock>().Single().Text).Contains("source is unavailable in the saved dossier revision", StringComparison.OrdinalIgnoreCase);
    }
}
