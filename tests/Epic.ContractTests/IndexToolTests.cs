using System.Text;
using System.Text.Json;
using Epic.Database.Migrations;
using Epic.Index;
using Epic.Index.Domain;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Modules.Index;
using Epic.Modules.Index.Composition;
using Epic.Testing;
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

    // Structured results that carry text the caller did not send. The connected model copy tools carry such text
    // too, as JSON in a text block, and their wire contracts are exercised in IndexPublishing.
    private static readonly string[] s_framed =
    [
        "index_catalog", "index_sources", "index_document_read", "index_document_summary_read", "index_document_summary_save",
        "index_dossier_list", "index_dossier_read", "index_dossier_page_read", "index_dossier_source_read", "index_dossier_draft_read",
        "index_dossier_upload", "index_create", "index_dossier_save"
    ];

    private readonly TemporaryDirectory _directory = new();

    private string Database => Path.Combine(_directory.Path, "epic.db");

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// The successful result of every Index tool has the shape its output schema declares. The tools that answer in
    /// text only declare none, and the tests of the typed requests and of a publish hold them. The tools that need a
    /// host are refused here, and the tests of the local copy hold them. A result with text that other people may have
    /// written leads with the notice for such text, and the description of its tool says so.
    /// </summary>
    /// <param name="cancellationToken">Cancels the listing when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C15")]
    public async Task Tools_SeededIndex_MatchTheDeclaredOutputSchemas(CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication.IndexToolCalls tools = await ArrangeAsync();
        var declared = (await ToolSurface.ListAsync(LocalIndexModule.Create(Epic.Testing.NoDatabase.Path), cancellationToken: cancellationToken))
            .ToDictionary(tool => tool.Name);
        var results = new List<(string Name, CallToolResult Result)>();
        CallToolResult Call(string name, object arguments)
        {
            CallToolResult result = tools.Call(name, arguments);
            results.Add((name, result));
            return result;
        }

        // Act
        Call("index_create", new { workspaceId = s_workspace, shortKey = "other", title = "Other" });
        Guid folder = Member(Call("index_folder_create", new { workspaceId = s_workspace, shortKey = Index, name = "Sources" }), "id").GetGuid();
        string document = Member(Member(Call("index_upload", new
        {
            uploadId = Guid.NewGuid(),
            workspaceId = s_workspace,
            shortKey = Index,
            folderId = folder,
            fileName = "Evidence.md",
            contentText = "# Evidence\n" + Passage + "\n"
        }), "receipt"), "documentId").GetString()!;
        Call("index_catalog", new { });
        Call("index_sources", new { workspaceId = s_workspace, shortKey = Index });
        Call("index_document_read", new { workspaceId = s_workspace, shortKey = Index, documentId = document });
        Guid request = Member(Call("index_document_summary_request",
            new { workspaceId = s_workspace, shortKey = Index, documentId = document, suggestTitle = true }), "requestId").GetGuid();
        Call("index_document_summary_read", new { requestId = request });
        Call("index_document_summary_save", new { requestId = request, sentences = new[] { "Evidence for the claim." }, suggestedTitle = "Evidence" });
        Call("index_document_summary_status", new { requestId = request });
        DossierDraft draft = Draft(document);
        Guid revision = Member(Call("index_dossier_save", new { workspaceId = s_workspace, shortKey = Index, draft }), "revisionId").GetGuid();
        Call("index_dossier_list", new { workspaceId = s_workspace, shortKey = Index });
        Call("index_dossier_read", new { workspaceId = s_workspace, shortKey = Index, dossierId = draft.DossierId });
        Call("index_dossier_page_read", new
        {
            workspaceId = s_workspace,
            shortKey = Index,
            dossierId = draft.DossierId,
            revisionId = revision,
            pageId = draft.Subpages[0].Page.Id
        });
        Call("index_dossier_source_read", new { workspaceId = s_workspace, shortKey = Index, dossierId = draft.DossierId, revisionId = revision, documentId = document });
        Call("index_dossier_draft_read", new { workspaceId = s_workspace, shortKey = Index, dossierId = draft.DossierId });
        Call("index_dossier_upload", new
        {
            workspaceId = s_workspace,
            shortKey = Index,
            dossierId = draft.DossierId,
            uploadRevisionId = Guid.NewGuid(),
            fileName = "Notes.md",
            contentText = "# Notes\n"
        });
        Call("index_dossier_activity", new { workspaceId = s_workspace, shortKey = Index, dossierId = draft.DossierId });

        // Assert
        await Assert.That(results.Select(result => result.Name).Distinct()).IsEquivalentTo(declared.Keys.Except(ToolSurface.TextOnly).Except(ToolSurface.NeedAHost));
        await Assert.That(results.SelectMany(result => ToolSurface.ResultProblems(declared[result.Name], result.Result))).IsEmpty();
        string[] framed = [.. results.Where(result => result.Result.StructuredContent!.Value.EnumerateObject().First().Name == "dataNotice")
            .Select(result => result.Name).Distinct()];
        await Assert.That(framed).IsEquivalentTo(s_framed);
        string[] described = [.. declared.Values.Where(tool => tool.Description!.EndsWith(ThirdPartyText.ToolDescription, StringComparison.Ordinal))
            .Select(tool => tool.Name)];
        await Assert.That(described).IsEquivalentTo([.. s_framed, "index_fetch", "index_publish_preview", "index_publish"]);
    }

    /// <summary>
    /// A long document is read in bounded parts that join to the whole text, and each part leads with the notice
    /// that the text is third-party data.
    /// </summary>
    [Test]
    public async Task Read_LongDocument_ReturnsBoundedPartsThatJoinToTheWholeText()
    {
        // Arrange
        IndexTestApplication.IndexToolCalls tools = await ArrangeAsync();
        string markdown = string.Concat(Enumerable.Range(0, 3000).Select(line => $"Line {line:D4} of the document.\n"));
        string document = Upload(tools, Folder(tools), "Long.md", markdown);
        var parts = new StringBuilder();
        int? offset = 0;
        var reads = 0;

        // Act
        while (offset is { } next)
        {
            CallToolResult result = tools.Call("index_document_read", new { workspaceId = s_workspace, shortKey = Index, documentId = document, offset = next });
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
    public async Task Upload_Text_StoresUtf8WithoutByteOrderMark()
    {
        // Arrange
        IndexTestApplication.IndexToolCalls tools = await ArrangeAsync();
        const string markdown = "# Résumé\r\nCafé 😀\n";

        // Act
        string document = Upload(tools, Folder(tools), "Text.md", markdown);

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
    public async Task Upload_InvalidContent_IsRejectedAndStoresNothing(string form)
    {
        // Arrange
        IndexTestApplication.IndexToolCalls tools = await ArrangeAsync();
        Guid folder = Folder(tools);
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
        CallToolResult actual = tools.Call("index_upload", arguments);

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
        WriteOutcome? outcome)
    {
        // Arrange
        IndexTestApplication.IndexToolCalls tools = await ArrangeAsync();
        var uploadId = Guid.NewGuid();
        var missingFolder = Guid.NewGuid();
        var missingWorkspace = Guid.NewGuid();
        const string content = "SGVsbG8=";

        // Act
        CallToolResult actual = scenario switch
        {
            "readMissingIndex" => tools.Sources(s_workspace, "absent"),
            "readMissingDocument" => tools.Read(s_workspace, Index, "abcdefgh"),
            "writeMissingIndex" => tools.Call("index_folder_create", new { workspaceId = s_workspace, shortKey = "absent", name = "Sources" }),
            "uploadMissingWorkspace" => tools.Upload(uploadId, missingWorkspace, Index, missingFolder, "Source.md", content, null, null, CancellationToken.None),
            "uploadMissingIndex" => tools.Upload(uploadId, s_workspace, "absent", missingFolder, "Source.md", content, null, null, CancellationToken.None),
            "uploadMissingFolder" => tools.Upload(uploadId, s_workspace, Index, missingFolder, "Source.md", content, null, null, CancellationToken.None),
            "uploadMissingDossier" => tools.UploadDossierSource(s_workspace, Index, Guid.NewGuid(), uploadId, "Source.md", content),
            "readInvalidDocumentId" => tools.Read(s_workspace, Index, "NOT-AN-ID"),
            _ => tools.Call("index_folder_create", new { workspaceId = s_workspace, shortKey = Index, name = "Sources/Nested" })
        };

        // Assert
        await Assert.That(actual.IsError).IsTrue();
        await Assert.That(actual.Meta?[ToolResults.FailureKey]?["failure"]?.GetValue<string>()).IsEqualTo(failure.ToString());
        await Assert.That(actual.Meta?[ToolResults.FailureKey]?["code"]?.GetValue<string>()).IsEqualTo(code);
        await Assert.That(ToolResults.WriteOutcomeOf(actual)).IsEqualTo(outcome);
        await Assert.That((await tools.Application.Catalogs.SourcesAsync(s_workspace, Index, CancellationToken.None)).Documents).IsEmpty();
    }

    /// <summary>
    /// A list of indexes is one answer, so what a new index adds to it is bounded: a longer title or description is
    /// refused before anything is stored.
    /// </summary>
    /// <param name="titleLength">The length of the title sent.</param>
    /// <param name="descriptionLength">The length of the description sent.</param>
    /// <param name="message">What the caller reads.</param>
    [Test]
    [EpicRequirement("REQ-C23")]
    [Arguments(KnowledgeIndex.MaximumTitleLength + 1, 0, "Use a title of up to 200 characters.")]
    [Arguments(5, KnowledgeIndex.MaximumDescriptionLength + 1, "Use a description of up to 2000 characters.")]
    public async Task Create_TitleOrDescriptionOverItsBound_IsRejectedAndStoresNoIndex(int titleLength, int descriptionLength, string message)
    {
        // Arrange
        IndexTestApplication.IndexToolCalls tools = await ArrangeAsync();
        var title = new string('t', titleLength);
        var description = new string('d', descriptionLength);

        // Act
        CallToolResult actual = tools.Call("index_create", new { workspaceId = s_workspace, shortKey = "other", title, description });

        // Assert
        await Assert.That(actual.Meta?[ToolResults.FailureKey]?["code"]?.GetValue<string>()).IsEqualTo(ModuleErrorCodes.Validation);
        await Assert.That(actual.Meta?[ToolResults.FailureKey]?["message"]?.GetValue<string>()).IsEqualTo(message);
        await Assert.That(ToolResults.WriteOutcomeOf(actual)).IsEqualTo(WriteOutcome.Rejected);
        await Assert.That((await tools.Application.Catalogs.CatalogAsync(CancellationToken.None)).Indexes.Select(index => index.ShortKey))
            .IsEquivalentTo([Index]);
    }

    /// <summary>
    /// A source that is uploaded to a dossier is listed with the sources of its index, so it has the bounds of an
    /// upload, and so does a folder.
    /// </summary>
    /// <param name="tool">The write.</param>
    /// <param name="message">What the caller reads.</param>
    [Test]
    [EpicRequirement("REQ-C23")]
    [Arguments("index_dossier_upload", "Use a title of up to 200 characters.")]
    [Arguments("index_upload", "Use a description of up to 2000 characters.")]
    [Arguments("index_folder_create", "Use a folder name of up to 255 characters.")]
    public async Task Write_ValueOverItsBound_IsRejectedAndStoresNothing(string tool, string message)
    {
        // Arrange
        IndexTestApplication.IndexToolCalls tools = await ArrangeAsync();
        Guid folder = Folder(tools);
        object arguments = tool switch
        {
            "index_dossier_upload" => new
            {
                workspaceId = s_workspace,
                shortKey = Index,
                dossierId = Guid.NewGuid(),
                uploadRevisionId = Guid.NewGuid(),
                folderId = (Guid?)null,
                fileName = "Source.md",
                contentBase64 = "SGVsbG8=",
                title = new string('t', MarkdownDocument.MaximumTitleLength + 1)
            },
            "index_upload" => new
            {
                uploadId = Guid.NewGuid(),
                workspaceId = s_workspace,
                shortKey = Index,
                folderId = folder,
                fileName = "Source.md",
                contentText = "# Source",
                description = new string('d', MarkdownDocument.MaximumDescriptionLength + 1)
            },
            _ => new { workspaceId = s_workspace, shortKey = Index, name = new string('n', Epic.Index.Domain.Folder.MaximumNameLength + 1) }
        };

        // Act
        CallToolResult actual = tools.Call(tool, arguments);

        // Assert
        await Assert.That(actual.Meta?[ToolResults.FailureKey]?["code"]?.GetValue<string>()).IsEqualTo(ModuleErrorCodes.Validation);
        await Assert.That(actual.Meta?[ToolResults.FailureKey]?["message"]?.GetValue<string>()).IsEqualTo(message);
        IndexSources sources = await tools.Application.Catalogs.SourcesAsync(s_workspace, Index, CancellationToken.None);
        await Assert.That((sources.Documents.Count, sources.Folders.Count)).IsEqualTo((0, 1));
    }

    /// <summary>
    /// A caller learns each bound of a new index, folder or upload from the description of the parameter that carries
    /// the value, before a longer value is refused.
    /// </summary>
    /// <param name="tool">The tool that takes the value.</param>
    /// <param name="parameter">The parameter that carries the value.</param>
    /// <param name="bound">The longest value that is accepted, in characters.</param>
    /// <param name="cancellationToken">Cancels the listing when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C23")]
    [Arguments("index_create", "title", KnowledgeIndex.MaximumTitleLength)]
    [Arguments("index_create", "description", KnowledgeIndex.MaximumDescriptionLength)]
    [Arguments("index_folder_create", "name", Epic.Index.Domain.Folder.MaximumNameLength)]
    [Arguments("index_upload", "fileName", MarkdownDocument.MaximumFileNameLength)]
    [Arguments("index_upload", "title", MarkdownDocument.MaximumTitleLength)]
    [Arguments("index_upload", "description", MarkdownDocument.MaximumDescriptionLength)]
    [Arguments("index_dossier_upload", "fileName", MarkdownDocument.MaximumFileNameLength)]
    [Arguments("index_dossier_upload", "title", MarkdownDocument.MaximumTitleLength)]
    public async Task Tools_ParameterWithABound_StatesTheBoundInItsDescription(string tool, string parameter, int bound,
        CancellationToken cancellationToken)
    {
        // Arrange
        IndexModule module = LocalIndexModule.Create(Epic.Testing.NoDatabase.Path);

        // Act
        IReadOnlyList<Tool> listed = await ToolSurface.ListAsync(module, cancellationToken: cancellationToken);

        // Assert
        JsonElement parameters = listed.Single(candidate => candidate.Name == tool).InputSchema.GetProperty("properties");
        await Assert.That(parameters.GetProperty(parameter).GetProperty("description").GetString())
            .Contains($"at most {bound} characters", StringComparison.Ordinal);
    }

    /// <summary>
    /// Rejects null document identifiers before they can become internal exceptions or uncertain writes.
    /// </summary>
    [Test]
    [Arguments("index_document_read", null)]
    [Arguments("index_document_summary_request", WriteOutcome.Rejected)]
    [Arguments("index_dossier_source_read", null)]
    [Arguments("index_dossier_save", WriteOutcome.Rejected)]
    public async Task Call_NullDocumentIdentity_ReportsValidation(string tool, WriteOutcome? outcome)
    {
        IndexTestApplication.IndexToolCalls tools = await ArrangeAsync();
        DossierDraft draft = Draft("abcdefgh") with { SourceIds = [null!] };
        object args = tool switch
        {
            "index_document_read" => new { workspaceId = s_workspace, shortKey = Index, documentId = (string?)null },
            "index_document_summary_request" => new { workspaceId = s_workspace, shortKey = Index, documentId = (string?)null, suggestTitle = false },
            "index_dossier_source_read" => new { workspaceId = s_workspace, shortKey = Index, dossierId = draft.DossierId, revisionId = draft.RevisionId, documentId = (string?)null },
            _ => new { workspaceId = s_workspace, shortKey = Index, draft }
        };

        CallToolResult actual = tools.Call(tool, args);

        await Assert.That(actual.IsError).IsTrue();
        await Assert.That(actual.Meta?[ToolResults.FailureKey]?["code"]?.GetValue<string>()).IsEqualTo(ModuleErrorCodes.Validation);
        await Assert.That(ToolResults.WriteOutcomeOf(actual)).IsEqualTo(outcome);
    }

    private async Task<IndexTestApplication.IndexToolCalls> ArrangeAsync()
    {
        await Epic.Testing.TestDatabase.CreateAsync(Database);
        await using (EpicDbContext db = EpicDbContextFactory.Create(Database))
        {
            db.InsertWorkspace(s_workspace.ToString("D"), WorkspaceCatalogScope.OrganizationId.ToString("D"), "tools", "Tools");
        }

        var store = new IndexTestStore(Database, new SqliteWorkspaceCatalogQueryService(Database));
        await store.CreateIndexAsync(new KnowledgeIndex(s_workspace, Index, "Research", ""), CancellationToken.None);
        return new IndexTestApplication(store).Tools(new CapabilityAuthorization(null));
    }

    private static Guid Folder(IndexTestApplication.IndexToolCalls tools) =>
        Member(tools.Call("index_folder_create", new { workspaceId = s_workspace, shortKey = Index, name = "Sources" }), "id").GetGuid();

    private static string Upload(IndexTestApplication.IndexToolCalls tools, Guid folder, string fileName, string markdown) =>
        Member(Member(tools.Call("index_upload", new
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
