using System.Text;
using System.Text.Json;
using Epic.Index;
using Epic.Infra.Hosted.SignIn;
using Epic.Mcp;
using Epic.Modules.Index;
using Epic.Testing;
using Epic.UnitTests;
using Epic.Workspace.Data.Sql;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Calls the Index tools through the MCP pipeline with the module in connected mode: the six tools of the first
/// slice give the results of standalone mode, every other tool is refused, and neither the token nor text of an
/// unusable answer reaches a result or the log.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class ConnectedIndexToolTests : IDisposable
{
    private const string Key = "wire";
    private const string NotAvailable =
        "This Index operation is not available in connected mode yet. Summaries and dossiers work only when local Epic is not connected to a host.";
    private const string RenewedToken = "access-token-two";
    private const string HostOnlyText = "text-only-the-host-knows";
    private static readonly string[] s_slice =
        ["index_catalog", "index_sources", "index_create", "index_folder_create", "index_upload", "index_document_read"];
    private static readonly Guid s_upload = new("10000000-0000-0000-0000-000000000021");
    private static readonly Guid s_dossier = new("10000000-0000-0000-0000-000000000022");
    private static readonly Guid s_revision = new("10000000-0000-0000-0000-000000000023");
    private static readonly Guid s_page = new("10000000-0000-0000-0000-000000000024");
    private static readonly Guid s_request = new("10000000-0000-0000-0000-000000000027");
    private readonly TemporaryDirectory _directory = new();

    private string Database => Path.Combine(_directory.Path, "epic.db");

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// The six tools of the first slice return, in connected mode, the payloads that are stored for standalone mode.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C02")]
    public async Task SliceTools_ConnectedToAHost_ReturnThePayloadsStoredForStandaloneMode(CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(cancellationToken);
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken);
        var generated = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        JsonElement Normalized(JsonElement value) => WebPayload.Normalize(value, generated);

        // Act
        CallToolResult created = await server.CallAsync("index_create",
            new { workspaceId = CatalogSeed.Workspace, shortKey = Key, title = "Wire contracts", description = "Frontend examples" }, cancellationToken);
        CallToolResult folder = await server.CallAsync("index_folder_create",
            new { workspaceId = CatalogSeed.Workspace, shortKey = Key, name = "Sources" }, cancellationToken);
        Guid folderId = folder.StructuredContent!.Value.GetProperty("id").GetGuid();
        generated.Add(folderId.ToString("D"), "10000000-0000-0000-0000-000000000026");
        CallToolResult uploaded = await server.CallAsync("index_upload", new
        {
            uploadId = s_upload,
            workspaceId = CatalogSeed.Workspace,
            shortKey = Key,
            folderId,
            fileName = "evidence.md",
            contentBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("# Evidence")),
            title = "Evidence",
            description = (string?)null
        }, cancellationToken);
        string documentId = uploaded.StructuredContent!.Value.GetProperty("receipt").GetProperty("documentId").GetString()!;
        generated.Add(documentId, "doc-0001");
        CallToolResult read = await server.CallAsync("index_document_read",
            new { workspaceId = CatalogSeed.Workspace, shortKey = Key, documentId }, cancellationToken);
        CallToolResult catalog = await server.CallAsync("index_catalog", new { }, cancellationToken);
        CallToolResult sources = await server.CallAsync("index_sources", new { workspaceId = CatalogSeed.Workspace, shortKey = Key }, cancellationToken);

        // Assert
        await WebPayload.MatchAsync("index_create", "seeded", created, cancellationToken, Normalized);
        await WebPayload.MatchAsync("index_folder_create", "seeded", folder, cancellationToken, Normalized);
        await WebPayload.MatchAsync("index_upload", "seeded", uploaded, cancellationToken, Normalized);
        await WebPayload.MatchAsync("index_document_read", "seeded", read, cancellationToken, Normalized);
        await WebPayload.MatchAsync("index_catalog", "populated", catalog, cancellationToken, Normalized);
        await WebPayload.MatchAsync("index_sources", "seeded", sources, cancellationToken, Normalized);
    }

    /// <summary>
    /// A tool outside the first slice is refused with the message of connected mode, and nothing is asked of the host.
    /// </summary>
    /// <param name="tool">The name of the tool.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C06")]
    [MethodDataSource(nameof(ToolsOutsideTheSlice))]
    public async Task ToolOutsideTheSlice_Connected_IsRefusedWithoutAskingTheHost(string tool, CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(cancellationToken);
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken);

        // Act
        CallToolResult result = await server.CallAsync(tool, ArgumentsOutsideTheSlice(tool), cancellationToken);

        // Assert
        await Assert.That((ConnectedIndexServer.FailureOf(result).Kind, ConnectedIndexServer.MessageOf(result), host.Exchanges.Count))
            .IsEqualTo(("Validation", NotAvailable, 0));
    }

    /// <summary>
    /// The refusal test names every Index tool that is not in the first slice.
    /// </summary>
    /// <param name="cancellationToken">Cancels the listing when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C06")]
    public async Task ToolsOutsideTheSlice_AreAllTheIndexToolsButTheSix(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(new ScriptedHost(), cancellationToken);

        // Act
        IList<McpClientTool> tools = await server.Client.ListToolsAsync(cancellationToken: cancellationToken);

        // Assert
        await Assert.That(tools.Select(tool => tool.Name).Except(s_slice)).IsEquivalentTo(ToolsOutsideTheSlice());
    }

    /// <summary>
    /// With the host stopped, a tool of the slice reports that the host is unavailable. A write says that nothing was stored.
    /// </summary>
    /// <param name="tool">The name of the tool.</param>
    /// <param name="writeOutcome">What the failure says about the write, if the tool writes.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C04")]
    [Arguments("index_catalog", null)]
    [Arguments("index_sources", null)]
    [Arguments("index_document_read", null)]
    [Arguments("index_create", "Rejected")]
    [Arguments("index_folder_create", "Rejected")]
    [Arguments("index_upload", "Rejected")]
    public async Task SliceTool_HostStopped_IsUnavailable(string tool, string? writeOutcome, CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(cancellationToken);
        host.Stopped = true;
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken);
        object arguments = tool switch
        {
            "index_catalog" => new { },
            "index_sources" => new { workspaceId = CatalogSeed.Workspace, shortKey = Key },
            "index_document_read" => new { workspaceId = CatalogSeed.Workspace, shortKey = Key, documentId = "0123abcd" },
            "index_create" => new { workspaceId = CatalogSeed.Workspace, shortKey = Key, title = "Wire contracts" },
            "index_folder_create" => new { workspaceId = CatalogSeed.Workspace, shortKey = Key, name = "Sources" },
            _ => new { uploadId = s_upload, workspaceId = CatalogSeed.Workspace, shortKey = Key, folderId = s_page, fileName = "evidence.md", contentText = "# Evidence" }
        };

        // Act
        CallToolResult result = await server.CallAsync(tool, arguments, cancellationToken);

        // Assert
        await Assert.That(ConnectedIndexServer.FailureOf(result)).IsEqualTo(("Unavailable", "MOD101", writeOutcome));
    }

    /// <summary>
    /// Without a sign-in, a tool of the slice is refused with the sign-in instruction and nothing is sent.
    /// </summary>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C11")]
    public async Task SliceTool_NobodySignedIn_IsRefusedWithTheSignInInstruction(CancellationToken cancellationToken)
    {
        // Arrange
        var host = new ScriptedHost();
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken, new FixedHostTokens(null));

        // Act
        CallToolResult result = await server.CallAsync("index_catalog", new { }, cancellationToken);

        // Assert
        await Assert.That((ConnectedIndexServer.FailureOf(result).Kind, host.Requests.Count)).IsEqualTo(("Forbidden", 0));
        await Assert.That(ConnectedIndexServer.MessageOf(result)).IsEqualTo("Sign-in required. Local Epic is connected to https://epic.test and has no "
            + "sign-in that the host accepts. Run this command in a terminal on this PC, then try again: " + ConnectedIndex.SignInCommand);
    }

    /// <summary>
    /// With the token source that the program runs with: no tool works before the person signed in, and after the
    /// sign-in the tool sends the token that the authorization server issued, to the host.
    /// </summary>
    /// <param name="signedIn">Whether the person ran the sign-in first.</param>
    /// <param name="failure">The failure kind of the tool result, or "none".</param>
    /// <param name="token">The token that the host received with the call, or "none".</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C11")]
    [Arguments(false, "Forbidden", "none")]
    [Arguments(true, "none", TestAuthorizationServer.AccessToken)]
    public async Task SliceTool_WithTheKeptSignIn_WorksOnlyAfterThePersonSignedIn(bool signedIn, string failure, string token,
        CancellationToken cancellationToken)
    {
        // Arrange
        using var network = new TestAuthorizationServer();
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(network, cancellationToken, store: new MemoryHostTokenStore());
        if (signedIn)
        {
            await server.Services.GetRequiredService<HostSignIn>()
                .SignInAsync(IndexModule.HostSignInPath, network.Browser(), TimeSpan.FromSeconds(20), cancellationToken);
        }

        network.Requests.Clear();

        // Act
        CallToolResult result = await server.CallAsync("index_catalog", new { }, cancellationToken);

        // Assert
        await Assert.That((ConnectedIndexServer.FailureOf(result).Kind ?? "none",
                network.Requests.Where(request => request.Address == TestAuthorizationServer.CatalogAddress).Select(request => request.Token).SingleOrDefault() ?? "none"))
            .IsEqualTo((failure, token));
    }

    /// <summary>
    /// Neither the first token nor a renewed one appears in a tool result or in the log, over calls that succeed, are
    /// refused, lose their answer, fail at the host and are redirected.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C08")]
    public async Task Tools_OverSuccessesAndFailures_PutNoTokenInAResultOrTheLog(CancellationToken cancellationToken)
    {
        // Arrange
        const string Sources = """{"folders":[],"documents":[]}""";
        ScriptedHost host = new ScriptedHost()
            .Answer(200, Sources)
            .Answer(401).Answer(200, Sources)
            .Fail(new IOException("The connection was closed."))
            .Answer(500, """{"message":"The request failed.","traceId":"0af7651916cd43dd8448eb211c80319c","writeOutcome":null}""")
            .Answer(500, """{"message":"The request failed.","traceId":"0af7651916cd43dd8448eb211c80319c","writeOutcome":null}""")
            .Answer((_, _) =>
            {
                HttpResponseMessage redirect = ScriptedHost.Response(302, null, "application/json");
                redirect.Headers.Location = new("https://other.test/api/index/catalog");
                return Task.FromResult(redirect);
            });
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken,
            new FixedHostTokens(ConnectedIndex.Token, RenewedToken));
        object scope = new { workspaceId = CatalogSeed.Workspace, shortKey = Key };

        // Act
        CallToolResult[] results =
        [
            await server.CallAsync("index_sources", scope, cancellationToken),
            await server.CallAsync("index_sources", scope, cancellationToken),
            await server.CallAsync("index_upload", new
            {
                uploadId = s_upload, workspaceId = CatalogSeed.Workspace, shortKey = Key, folderId = s_page, fileName = "evidence.md", contentText = "# Evidence"
            }, cancellationToken),
            await server.CallAsync("index_catalog", new { }, cancellationToken),
            await server.CallAsync("index_document_read", new { workspaceId = CatalogSeed.Workspace, shortKey = Key, documentId = "0123abcd" }, cancellationToken)
        ];

        // Assert
        string everything = string.Join('\n', results.Select(result => JsonSerializer.Serialize(result, ModuleContract.Json)))
            + string.Join('\n', server.Log.Entries.Select(Text));
        await Assert.That(host.Requests.Select(request => request.Token ?? "").Distinct()).IsEquivalentTo([ConnectedIndex.Token, RenewedToken]);
        await Assert.That(results.Select(result => ConnectedIndexServer.FailureOf(result).Kind ?? "none"))
            .IsEquivalentTo(["none", "none", "OutcomeUnknown", "Unavailable", "Unavailable"]);
        await Assert.That(everything).DoesNotContain(ConnectedIndex.Token).And.DoesNotContain(RenewedToken);
    }

    /// <summary>
    /// An answer of the wrong form or above the size limit is reported as unavailable. The log names the reason and
    /// holds no text of the answer.
    /// </summary>
    /// <param name="oversized">Whether the answer is too large instead of misshapen.</param>
    /// <param name="reason">A fragment of the logged reason.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C15")]
    [Arguments(false, "does not have the form of IndexCatalog")]
    [Arguments(true, "larger than local Epic accepts")]
    public async Task Catalog_UnusableAnswer_IsUnavailableWithALoggedReasonAndNoTextOfTheAnswer(bool oversized, string reason,
        CancellationToken cancellationToken)
    {
        // Arrange
        string body = oversized
            ? $$"""{"workspaces":[],"indexes":[],"padding":"{{HostOnlyText}}{{new string('x', 11 * 1024 * 1024)}}"}"""
            : $$"""{"workspaces":"{{HostOnlyText}}","indexes":[]}""";
        ScriptedHost host = new ScriptedHost().Answer(200, body);
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken);

        // Act
        CallToolResult result = await server.CallAsync("index_catalog", new { }, cancellationToken);

        // Assert
        string log = string.Join('\n', server.Log.Entries.Where(entry => entry.Category == "Epic.Tools").Select(Text));
        await Assert.That(ConnectedIndexServer.FailureOf(result)).IsEqualTo(("Unavailable", "MOD101", null));
        await Assert.That(log).Contains(reason).And.DoesNotContain(HostOnlyText);
        await Assert.That(JsonSerializer.Serialize(result, ModuleContract.Json)).DoesNotContain(HostOnlyText);
    }

    /// <summary>
    /// In connected mode the module registers nothing that opens the local database, so the local Index tables are
    /// neither read nor written. In standalone mode it registers the local store and nothing of connected mode.
    /// </summary>
    /// <param name="connected">Whether the module is composed for connected mode.</param>
    /// <param name="expected">The storage assembly whose services are registered.</param>
    /// <param name="absent">The storage assembly whose services are not registered.</param>
    [Test]
    [EpicRequirement("REQ-C03")]
    [EpicRequirement("REQ-C06")]
    [Arguments(true, "Epic.Index.Data.Remote", "Epic.Index.Data.Sql")]
    [Arguments(false, "Epic.Index.Data.Sql", "Epic.Index.Data.Remote")]
    public async Task ConfigureServices_ForAMode_RegistersTheStorageOfThatModeOnly(bool connected, string expected, string absent)
    {
        // Arrange
        var services = new ServiceCollection();
        var module = new IndexModule(connected ? ConnectedIndex.Settings : null);

        // Act
        module.ConfigureServices(services);

        // Assert
        string[] assemblies = [.. services
            .SelectMany(service => new[] { service.ServiceType, service.ImplementationType, service.ImplementationInstance?.GetType() }
                .Concat(service.ServiceType.GenericTypeArguments))
            .OfType<Type>().Select(type => type.Assembly.GetName().Name!).Distinct()];
        await Assert.That(assemblies).Contains(expected).And.DoesNotContain(absent);
        await Assert.That(assemblies.Any(name => name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal))).IsEqualTo(!connected);
    }

    /// <summary>
    /// Lists the Index tools that connected mode does not offer yet.
    /// </summary>
    /// <returns>The names of the tools.</returns>
    public static IEnumerable<string> ToolsOutsideTheSlice() =>
    [
        "index_document_summary_request", "index_document_summary_read", "index_document_summary_save", "index_document_summary_status",
        "index_dossier_list", "index_dossier_read", "index_dossier_page_read", "index_dossier_source_read", "index_dossier_draft_read",
        "index_dossier_save", "index_dossier_upload", "index_dossier_activity"
    ];

    private static object ArgumentsOutsideTheSlice(string tool)
    {
        Guid workspaceId = CatalogSeed.Workspace;
        return tool switch
        {
            "index_document_summary_request" => new { workspaceId, shortKey = Key, documentId = "0123abcd", suggestTitle = true },
            "index_document_summary_read" or "index_document_summary_status" => new { requestId = s_request },
            "index_document_summary_save" => new { requestId = s_request, sentences = new[] { "Evidence for the claim." }, suggestedTitle = "Evidence" },
            "index_dossier_list" => new { workspaceId, shortKey = Key },
            "index_dossier_read" or "index_dossier_draft_read" or "index_dossier_activity" => new { workspaceId, shortKey = Key, dossierId = s_dossier },
            "index_dossier_page_read" => new { workspaceId, shortKey = Key, dossierId = s_dossier, revisionId = s_revision, pageId = s_page },
            "index_dossier_source_read" => new { workspaceId, shortKey = Key, dossierId = s_dossier, revisionId = s_revision, documentId = "0123abcd" },
            "index_dossier_save" => new { workspaceId, shortKey = Key, draft = Draft() },
            "index_dossier_upload" => new
            {
                workspaceId, shortKey = Key, dossierId = s_dossier, uploadRevisionId = s_revision, fileName = "Notes.md", contentText = "# Notes\n"
            },
            _ => throw new InvalidOperationException($"No arguments are known for {tool}.")
        };
    }

    // A main page that embeds one statement citing a document, and one subpage.
    private static DossierDraft Draft()
    {
        var statementRevision = new Guid("10000000-0000-0000-0000-000000000031");
        return new DossierDraft(s_dossier, s_revision, null, "Dossier", "", "Summary",
            new DossierPageDraft(s_page, "Main", "Main body", [new DossierEmbedDraft(statementRevision, 4)]),
            [new DossierLinkDraft(new DossierPageDraft(new Guid("10000000-0000-0000-0000-000000000032"), "Details", "Subpage body"), "For details.")],
            ["0123abcd"],
            [new DossierStatementDraft(new Guid("10000000-0000-0000-0000-000000000033"), statementRevision, "Claim",
                [new SourceReferenceDraft("Evidence", "Evidence.md", "An exact passage.", new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), DocumentId: "0123abcd")])]);
    }

    private static string Text(FailureLogCapture.Entry entry) =>
        $"{entry.Category} {entry.Message} {entry.Cause} {string.Join(' ', entry.Scope.Select(field => $"{field.Key}={field.Value}"))}";

    // A host that keeps its Index data in a database of its own, seeded with one workspace.
    private async Task<ReferenceIndexHost> HostAsync(CancellationToken cancellationToken)
    {
        await TestDatabase.CreateAsync(Database, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(Database, cancellationToken: cancellationToken);
        var local = new IndexTestApplication(new IndexTestStore(Database, new SqliteWorkspaceCatalogQueryService(Database)));
        return new(local.Catalogs, local.Documents, ConnectedIndex.Token);
    }
}
