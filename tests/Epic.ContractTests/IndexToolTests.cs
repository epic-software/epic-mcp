using System.Text;
using System.Text.Json;
using Epic.Database.Migrations;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Modules.Index;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests;

/// <summary>
/// Calls the Index tools as registered and checks their results against the schemas they declare, the
/// third-party notice, the bounded document reads and the text upload.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class IndexToolTests : IDisposable
{
    private const string Index = "research";
    private const string Passage = "An exact passage.";
    private static readonly Guid s_workspace = new("40000000-0000-0000-0000-0000000000ab");
    private readonly TemporaryDirectory _directory = new();

    private string Database => Path.Combine(_directory.Path, "epic.db");

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// The successful result of every Index tool has the shape its output schema declares.
    /// </summary>
    /// <param name="cancellationToken">Cancels the listing when the test run stops.</param>
    [Test]
    public async Task Tools_SeededIndex_MatchTheDeclaredOutputSchemas(CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication.IndexToolCalls tools = await ArrangeAsync(cancellationToken);
        var declared = (await ToolSurface.ListAsync(new IndexModule(), cancellationToken: cancellationToken))
            .ToDictionary(tool => tool.Name);
        var results = new List<(string Name, CallToolResult Result)>();
        async Task<CallToolResult> CallAsync(string name, object arguments)
        {
            CallToolResult result = await tools.CallAsync(name, arguments);
            results.Add((name, result));
            return result;
        }

        // Act
        await CallAsync("index_create", new { workspaceId = s_workspace, shortKey = "other", title = "Other" });
        Guid folder = Member(await CallAsync("index_folder_create", new { workspaceId = s_workspace, shortKey = Index, name = "Sources" }), "id").GetGuid();
        string document = Member(Member(await CallAsync("index_upload", new
        {
            uploadId = Guid.NewGuid(),
            workspaceId = s_workspace,
            shortKey = Index,
            folderId = folder,
            fileName = "Evidence.md",
            contentText = "# Evidence\n" + Passage + "\n"
        }), "receipt"), "documentId").GetString()!;
        await CallAsync("index_catalog", new { });
        await CallAsync("index_sources", new { workspaceId = s_workspace, shortKey = Index });
        await CallAsync("index_document_read", new { workspaceId = s_workspace, shortKey = Index, documentId = document });
        Guid request = Member(await CallAsync("index_document_summary_request",
            new { workspaceId = s_workspace, shortKey = Index, documentId = document, suggestTitle = true }), "requestId").GetGuid();
        await CallAsync("index_document_summary_read", new { requestId = request });
        await CallAsync("index_document_summary_save", new { requestId = request, sentences = new[] { "Evidence for the claim." }, suggestedTitle = "Evidence" });
        await CallAsync("index_document_summary_status", new { requestId = request });
        DossierDraft draft = Draft(document);
        Guid revision = Member(await CallAsync("index_dossier_save", new { workspaceId = s_workspace, shortKey = Index, draft }), "revisionId").GetGuid();
        await CallAsync("index_dossier_list", new { workspaceId = s_workspace, shortKey = Index });
        await CallAsync("index_dossier_read", new { workspaceId = s_workspace, shortKey = Index, dossierId = draft.DossierId });
        await CallAsync("index_dossier_page_read", new
        {
            workspaceId = s_workspace,
            shortKey = Index,
            dossierId = draft.DossierId,
            revisionId = revision,
            pageId = draft.Subpages[0].Page.Id
        });
        await CallAsync("index_dossier_source_read", new { workspaceId = s_workspace, shortKey = Index, dossierId = draft.DossierId, revisionId = revision, documentId = document });
        await CallAsync("index_dossier_draft_read", new { workspaceId = s_workspace, shortKey = Index, dossierId = draft.DossierId });
        await CallAsync("index_dossier_upload", new
        {
            workspaceId = s_workspace,
            shortKey = Index,
            dossierId = draft.DossierId,
            uploadRevisionId = Guid.NewGuid(),
            fileName = "Notes.md",
            contentText = "# Notes\n"
        });
        await CallAsync("index_dossier_activity", new { workspaceId = s_workspace, shortKey = Index, dossierId = draft.DossierId });

        // Assert
        await Assert.That(results.Select(result => result.Name).Distinct()).IsEquivalentTo(declared.Keys);
        await Assert.That(results.SelectMany(result => ToolSurface.ResultProblems(declared[result.Name], result.Result))).IsEmpty();
    }

    /// <summary>
    /// A long document is read in bounded parts that join to the whole text, and each part leads with the notice
    /// that the text is third-party data.
    /// </summary>
    [Test]
    public async Task Read_LongDocument_ReturnsBoundedPartsThatJoinToTheWholeText(CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication.IndexToolCalls tools = await ArrangeAsync(cancellationToken);
        string markdown = string.Concat(Enumerable.Range(0, 3000).Select(line => $"Line {line:D4} of the document.\n"));
        string document = await UploadAsync(tools, await FolderAsync(tools), "Long.md", markdown);
        var parts = new StringBuilder();
        int? offset = 0;
        var reads = 0;

        // Act
        while (offset is { } next)
        {
            CallToolResult result = await tools.CallAsync("index_document_read", new { workspaceId = s_workspace, shortKey = Index, documentId = document, offset = next });
            JsonElement content = result.StructuredContent!.Value;
            await Assert.That(content.EnumerateObject().First().Name).IsEqualTo("dataNotice");
            string part = content.GetProperty("markdown").GetString()!;
            await Assert.That(part.Length).IsLessThanOrEqualTo(TextWindow.DefaultLimit);
            parts.Append(part);
            JsonElement window = content.GetProperty("window");
            offset = window.GetProperty("nextOffset").ValueKind == JsonValueKind.Null ? null : window.GetProperty("nextOffset").GetInt32();
            reads++;
        }

        // Assert
        await Assert.That(reads).IsGreaterThan(1);
        await Assert.That(parts.ToString()).IsEqualTo(markdown);
    }

    /// <summary>
    /// Text a model uploads is stored as UTF-8 without a byte order mark and reads back unchanged.
    /// </summary>
    [Test]
    public async Task Upload_Text_StoresUtf8WithoutByteOrderMark(CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication.IndexToolCalls tools = await ArrangeAsync(cancellationToken);
        const string markdown = "# Résumé\r\nCafé 😀\n";

        // Act
        string document = await UploadAsync(tools, await FolderAsync(tools), "Text.md", markdown);

        // Assert
        IndexSources sources = await tools.Application.Catalogs.SourcesAsync(s_workspace, Index, CancellationToken.None);
        await Assert.That(sources.Documents.Single().Size).IsEqualTo(Encoding.UTF8.GetByteCount(markdown));
        await Assert.That(await tools.Application.Documents.ReadMarkdownAsync(s_workspace, Index, document, CancellationToken.None)).IsEqualTo(markdown);
    }

    /// <summary>
    /// An upload that gives both content forms, neither, or text above the size limit is refused before anything is stored.
    /// </summary>
    /// <param name="form">Which content the call gives.</param>
    [Test]
    [Arguments("both")]
    [Arguments("neither")]
    [Arguments("oversized")]
    public async Task Upload_InvalidContent_IsRejectedAndStoresNothing(string form, CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication.IndexToolCalls tools = await ArrangeAsync(cancellationToken);
        Guid folder = await FolderAsync(tools);
        object arguments = form switch
        {
            "both" => new
            {
                uploadId = Guid.NewGuid(),
                workspaceId = s_workspace,
                shortKey = Index,
                folderId = folder,
                fileName = "A.md",
                contentText = "A",
                contentBase64 = Convert.ToBase64String("A"u8.ToArray())
            },
            "neither" => new { uploadId = Guid.NewGuid(), workspaceId = s_workspace, shortKey = Index, folderId = folder, fileName = "A.md" },
            _ => new
            {
                uploadId = Guid.NewGuid(),
                workspaceId = s_workspace,
                shortKey = Index,
                folderId = folder,
                fileName = "A.md",
                contentText = new string('a', (int)MarkdownDocument.MaximumSize + 1)
            }
        };

        // Act
        CallToolResult actual = await tools.CallAsync("index_upload", arguments);

        // Assert
        await Assert.That(actual.IsError).IsTrue();
        await Assert.That(ToolResults.WriteOutcomeOf(actual)).IsEqualTo(WriteOutcome.Rejected);
        await Assert.That((await tools.Application.Catalogs.SourcesAsync(s_workspace, Index, CancellationToken.None)).Documents).IsEmpty();
    }

    /// <summary>
    /// A call that addresses an index or a document the selected scope does not hold fails as not found, and a
    /// call whose input breaks a rule fails as a validation failure, each with its stable code.
    /// </summary>
    /// <param name="scenario">Which call fails.</param>
    /// <param name="failure">The classification the caller reads.</param>
    /// <param name="code">The stable module error code.</param>
    /// <param name="outcome">The write outcome a write tool states, or null for a read tool.</param>
    [Test]
    [Arguments("readMissingIndex", ModuleFailure.NotFound, "MOD104", null)]
    [Arguments("readMissingDocument", ModuleFailure.NotFound, "MOD104", null)]
    [Arguments("writeMissingIndex", ModuleFailure.NotFound, "MOD104", WriteOutcome.Rejected)]
    [Arguments("uploadMissingWorkspace", ModuleFailure.NotFound, "MOD104", WriteOutcome.Rejected)]
    [Arguments("uploadMissingIndex", ModuleFailure.NotFound, "MOD104", WriteOutcome.NotCommitted)]
    [Arguments("uploadMissingFolder", ModuleFailure.NotFound, "MOD104", WriteOutcome.NotCommitted)]
    [Arguments("uploadMissingDossier", ModuleFailure.NotFound, "MOD104", WriteOutcome.NotCommitted)]
    [Arguments("readInvalidDocumentId", ModuleFailure.Validation, "MOD103", null)]
    [Arguments("writeInvalidFolderName", ModuleFailure.Validation, "MOD103", WriteOutcome.Rejected)]
    public async Task Call_MissingScopeOrBrokenRule_ReportsItsClassification(string scenario, ModuleFailure failure, string code,
        WriteOutcome? outcome, CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication.IndexToolCalls tools = await ArrangeAsync(cancellationToken);
        var uploadId = Guid.NewGuid();
        var missingFolder = Guid.NewGuid();
        var missingWorkspace = Guid.NewGuid();
        const string content = "SGVsbG8=";

        // Act
        CallToolResult actual = await (scenario switch
        {
            "readMissingIndex" => tools.SourcesAsync(s_workspace, "absent"),
            "readMissingDocument" => tools.ReadAsync(s_workspace, Index, "abcdefgh"),
            "writeMissingIndex" => tools.CallAsync("index_folder_create", new { workspaceId = s_workspace, shortKey = "absent", name = "Sources" }),
            "uploadMissingWorkspace" => tools.UploadAsync(uploadId, missingWorkspace, Index, missingFolder, "Source.md", content, null, null),
            "uploadMissingIndex" => tools.UploadAsync(uploadId, s_workspace, "absent", missingFolder, "Source.md", content, null, null),
            "uploadMissingFolder" => tools.UploadAsync(uploadId, s_workspace, Index, missingFolder, "Source.md", content, null, null),
            "uploadMissingDossier" => tools.UploadDossierSourceAsync(s_workspace, Index, Guid.NewGuid(), uploadId, "Source.md", content),
            "readInvalidDocumentId" => tools.ReadAsync(s_workspace, Index, "NOT-AN-ID"),
            _ => tools.CallAsync("index_folder_create", new { workspaceId = s_workspace, shortKey = Index, name = "Sources/Nested" })
        });

        // Assert
        await Assert.That(actual.IsError).IsTrue();
        await Assert.That(actual.Meta?[ToolResults.FailureKey]?["failure"]?.GetValue<string>()).IsEqualTo(failure.ToString());
        await Assert.That(actual.Meta?[ToolResults.FailureKey]?["code"]?.GetValue<string>()).IsEqualTo(code);
        await Assert.That(ToolResults.WriteOutcomeOf(actual)).IsEqualTo(outcome);
        await Assert.That((await tools.Application.Catalogs.SourcesAsync(s_workspace, Index, CancellationToken.None)).Documents).IsEmpty();
    }

    /// <summary>
    /// Rejects null document identifiers before they can become internal exceptions or uncertain writes.
    /// </summary>
    [Test]
    [Arguments("index_document_read", null)]
    [Arguments("index_document_summary_request", WriteOutcome.Rejected)]
    [Arguments("index_dossier_source_read", null)]
    [Arguments("index_dossier_save", WriteOutcome.Rejected)]
    public async Task Call_NullDocumentIdentity_ReportsValidation(string tool, WriteOutcome? outcome, CancellationToken cancellationToken)
    {
        IndexTestApplication.IndexToolCalls tools = await ArrangeAsync(cancellationToken);
        DossierDraft draft = Draft("abcdefgh") with { SourceIds = [null!] };
        object args = tool switch
        {
            "index_document_read" => new { workspaceId = s_workspace, shortKey = Index, documentId = (string?)null },
            "index_document_summary_request" => new { workspaceId = s_workspace, shortKey = Index, documentId = (string?)null, suggestTitle = false },
            "index_dossier_source_read" => new { workspaceId = s_workspace, shortKey = Index, dossierId = draft.DossierId, revisionId = draft.RevisionId, documentId = (string?)null },
            _ => new { workspaceId = s_workspace, shortKey = Index, draft }
        };

        CallToolResult actual = await tools.CallAsync(tool, args);

        await Assert.That(actual.IsError).IsTrue();
        await Assert.That(actual.Meta?[ToolResults.FailureKey]?["code"]?.GetValue<string>()).IsEqualTo(ModuleErrorCodes.Validation);
        await Assert.That(ToolResults.WriteOutcomeOf(actual)).IsEqualTo(outcome);
    }

    private async Task<IndexTestApplication.IndexToolCalls> ArrangeAsync(CancellationToken cancellationToken)
    {
        IndexTestApplication app = await IndexTestApplication.CreateAsync(Database, s_workspace, "tools", "Tools", Index, cancellationToken);
        return app.Tools(new CapabilityAuthorization(null), cancellationToken);
    }

    private static async Task<Guid> FolderAsync(IndexTestApplication.IndexToolCalls tools) =>
        Member(await tools.CallAsync("index_folder_create", new { workspaceId = s_workspace, shortKey = Index, name = "Sources" }), "id").GetGuid();

    private static async Task<string> UploadAsync(IndexTestApplication.IndexToolCalls tools, Guid folder, string fileName, string markdown) =>
        Member(Member(await tools.CallAsync("index_upload", new
        {
            uploadId = Guid.NewGuid(),
            workspaceId = s_workspace,
            shortKey = Index,
            folderId = folder,
            fileName,
            contentText = markdown
        }), "receipt"), "documentId").GetString()!;

    private static JsonElement Member(CallToolResult result, string name) =>
        result.IsError == true
            ? throw new InvalidOperationException(string.Join(" ", result.Content.OfType<TextContentBlock>().Select(block => block.Text)))
            : result.StructuredContent!.Value.GetProperty(name);

    private static JsonElement Member(JsonElement element, string name) => element.GetProperty(name);

    // A main page that embeds one statement citing the uploaded document, and one subpage.
    private static DossierDraft Draft(string document)
    {
        var statementRevision = Guid.NewGuid();
        return new DossierDraft(Guid.NewGuid(), Guid.NewGuid(), null, "Dossier", "", "Summary",
            new DossierPageDraft(Guid.NewGuid(), "Main", "Main body", [new DossierEmbedDraft(statementRevision, 4)]),
            [new DossierLinkDraft(new DossierPageDraft(Guid.NewGuid(), "Details", "Subpage body"), "For details.")],
            [document],
            [new DossierStatementDraft(Guid.NewGuid(), statementRevision, "Claim",
                [new SourceReferenceDraft("Evidence", "Evidence.md", Passage, new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), DocumentId: document)])]);
    }
}
