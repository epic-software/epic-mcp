using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Epic.Index;
using Epic.Modules.Reviews.Live;
using Epic.Reviews.Live;
using Epic.Testing;
using Epic.Workspace.Data.Sql;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Calls the dossier tools and the list tools of a connected installation through the MCP pipeline against a host that
/// states every operation: a dossier tool gives the payloads that are stored for standalone mode, and a list tool
/// reports each page of the host to a client that asked for progress.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class ConnectedDossierToolTests : IDisposable
{
    private const string Key = "wire";
    private const string Connected = "connected";
    private static readonly Guid s_dossier = new("10000000-0000-0000-0000-000000000022");
    private static readonly Guid s_revision = new("10000000-0000-0000-0000-000000000023");
    private static readonly Guid s_page = new("10000000-0000-0000-0000-000000000024");
    private static readonly Guid s_uploadRevision = new("10000000-0000-0000-0000-000000000025");
    private readonly TemporaryDirectory _directory = new();

    private string Database => Path.Combine(_directory.Path, "epic.db");

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// Every dossier tool that names the connected storage returns the payload that is stored for standalone mode. One
    /// member differs: a result of the host names the connected storage, where a stored payload names the local one.
    /// The server has no local database, so none of these results can come from one.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C02")]
    public async Task DossierTools_AgainstAHostThatStatesThem_ReturnThePayloadsStoredForStandaloneMode(CancellationToken cancellationToken)
    {
        // Arrange
        (ReferenceIndexHost host, IndexTestApplication onTheHost) = await HostAsync(cancellationToken);
        (Guid folderId, string documentId) = await EvidenceAsync(onTheHost, cancellationToken);
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken);
        var generated = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [Connected] = "local", [documentId] = "doc-0001" };
        Guid workspaceId = CatalogSeed.Workspace;
        var draft = new DossierDraft(s_dossier, s_revision, null, "Contract dossier", "", "One source", new(s_page, "Overview", "Sample text"),
            [], [documentId], []);
        object dossier = new { workspaceId, shortKey = Key, dossierId = s_dossier, storage = Connected };

        // Act
        (string Tool, CallToolResult Result)[] results =
        [
            ("index_dossier_save", await server.CallAsync("index_dossier_save",
                new { workspaceId, shortKey = Key, draft, storage = Connected }, cancellationToken)),
            ("index_dossier_list", await server.CallAsync("index_dossier_list",
                new { workspaceId, shortKey = Key, storage = Connected }, cancellationToken)),
            ("index_dossier_read", await server.CallAsync("index_dossier_read", dossier, cancellationToken)),
            ("index_dossier_draft_read", await server.CallAsync("index_dossier_draft_read", dossier, cancellationToken)),
            ("index_dossier_activity", await server.CallAsync("index_dossier_activity", dossier, cancellationToken)),
            ("index_dossier_page_read", await server.CallAsync("index_dossier_page_read",
                new { workspaceId, shortKey = Key, dossierId = s_dossier, revisionId = s_revision, pageId = s_page, storage = Connected }, cancellationToken)),
            ("index_dossier_source_read", await server.CallAsync("index_dossier_source_read",
                new { workspaceId, shortKey = Key, dossierId = s_dossier, revisionId = s_revision, documentId, storage = Connected }, cancellationToken)),
            ("index_dossier_upload", await server.CallAsync("index_dossier_upload", new
            {
                workspaceId,
                shortKey = Key,
                dossierId = s_dossier,
                uploadRevisionId = s_uploadRevision,
                folderId,
                fileName = "follow-up.md",
                contentBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("# Follow-up")),
                title = "Follow-up",
                storage = Connected
            }, cancellationToken))
        ];

        // Assert
        await Assert.That(results.Select(static result => result.Tool)).IsEquivalentTo(ConnectedIndexToolTests.DossierTools());
        await Assert.That(results.Select(static result => StorageOf(result.Result) ?? "none").Distinct()).IsEquivalentTo([Connected]);
        generated.Add(results.Single(static result => result.Tool == "index_dossier_read").Result.StructuredContent!.Value
            .GetProperty("mainPage").GetProperty("revisionId").GetString()!, "10000000-0000-0000-0000-000000000028");
        foreach ((string tool, CallToolResult result) in results)
        {
            await WebPayload.MatchAsync(tool, "seeded", result, cancellationToken, value => WebPayload.Normalize(value, generated));
        }
    }

    /// <summary>
    /// A list tool reports each page of the host to a client that gave its call a progress token, and the same call
    /// without a token sends no notification at all. The result holds the whole list in both cases.
    /// </summary>
    /// <param name="tool">The name of the tool.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C16")]
    [Arguments("index_catalog")]
    [Arguments("index_sources")]
    [Arguments("index_dossier_list")]
    public async Task ListTool_ProgressToken_ReportsEachPageAndNothingWithoutAToken(string tool, CancellationToken cancellationToken)
    {
        // Arrange
        (ReferenceIndexHost host, IndexTestApplication onTheHost) = await HostAsync(cancellationToken);
        // A page of one byte holds one entry. Each of the three lists holds two: an index and its workspace, a document
        // and its folder, and two dossiers.
        host.LargestPageBytes = 1;
        await EvidenceAsync(onTheHost, cancellationToken);
        foreach (Guid dossier in new[] { s_dossier, s_revision })
        {
            await onTheHost.Dossiers.SaveDossierAsync(CatalogSeed.Workspace, Key, new(dossier, Guid.NewGuid(), null, "Dossier", "", "Summary",
                new(Guid.NewGuid(), "Overview", "Sample text"), [], []), cancellationToken);
        }

        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken);
        var notified = new ConcurrentQueue<JsonElement>();
        var reported = new TaskCompletionSource();
        await using IAsyncDisposable handler = server.Client.RegisterNotificationHandler(NotificationMethods.ProgressNotification, (notification, _) =>
        {
            notified.Enqueue(JsonElement.Parse(notification.Params!.ToJsonString()));
            if (notified.Count == 2)
            {
                reported.TrySetResult();
            }

            return ValueTask.CompletedTask;
        });
        Dictionary<string, object?> arguments = tool == "index_catalog"
            ? new() { ["storage"] = Connected }
            : new() { ["workspaceId"] = CatalogSeed.Workspace, ["shortKey"] = Key, ["storage"] = Connected };

        // Act
        CallToolResult silent = await server.Client.CallToolAsync(tool, arguments, cancellationToken: cancellationToken);
        CallToolResult reporting = await server.Client.CallToolAsync(tool, arguments, new IgnoredProgress(), cancellationToken: cancellationToken);
        await reported.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);

        // Assert
        // A report can arrive after the response, so it is read from a handler that outlives the call. A call without a
        // token has no token to report under, so every report counted here belongs to the second call.
        await Assert.That(silent.StructuredContent!.Value.GetRawText()).IsEqualTo(reporting.StructuredContent!.Value.GetRawText());
        await Assert.That(notified.Select(static report => (report.GetProperty("progress").GetDouble(), report.TryGetProperty("total", out _),
                report.GetProperty("message").GetString() ?? "")).OrderBy(static report => report.Item1))
            .IsEquivalentTo([(1d, false, "Read 1 entry of the list in 1 page."), (2d, false, "Read 2 entries of the list in 2 pages.")]);
    }

    /// <summary>Picking a connected subpage resolves only that revision into the brief.</summary>
    [Test]
    [EpicRequirement("connected-review-execution")]
    public async Task LiveReview_ResolvesSelectedSubpage(CancellationToken cancellationToken)
    {
        (ReferenceIndexHost host, IndexTestApplication onTheHost) = await HostAsync(cancellationToken);
        (_, string documentId) = await EvidenceAsync(onTheHost, cancellationToken);
        await using var remote = new ConnectedIndex(host);
        await using ServiceProvider services = new ServiceCollection()
            .AddKeyedSingleton(IndexStorage.Connected, remote.Operations).BuildServiceProvider();
        var page = new DossierPageDraft(Guid.NewGuid(), "Exceptions", "Orders already dispatched stay open.");
        var draft = new DossierDraft(s_dossier, s_revision, null, "Orders", "", "Dispatch", new(s_page, "Overview", "Orders"),
            [new(page, "Read before cancellation")], [documentId], []);
        await remote.Dossiers.SaveDossierAsync(CatalogSeed.Workspace, Key, draft, cancellationToken);
        var sources = new ReviewSources(services);
        ContextPin[] list = await sources.ResolveAsync("Index", Guid.Empty, CatalogSeed.Workspace, cancellationToken);
        ContextPin choice = list.Single(x => x.Title.EndsWith("Exceptions", StringComparison.Ordinal));
        ContextPin pin = (await sources.ResolveAsync("Index", Guid.Empty, CatalogSeed.Workspace, cancellationToken, [choice.Key])).Single();
        await Assert.That(choice.Text).IsEmpty();
        await Assert.That(pin.Revision).IsEqualTo(choice.Revision);
        await Assert.That(pin.Text).IsEqualTo(page.Markdown);
    }

    private static string? StorageOf(CallToolResult result) =>
        result.StructuredContent is { } content && content.TryGetProperty("storage", out JsonElement storage) ? storage.GetString() : null;

    // An index with one folder and one document, as the stored payloads have it.
    private static async Task<(Guid FolderId, string DocumentId)> EvidenceAsync(IndexTestApplication onTheHost, CancellationToken cancellationToken)
    {
        IIndexCatalogs catalogs = onTheHost.Catalogs;
        IIndexDocuments documents = onTheHost.Documents;
        await catalogs.CreateIndexAsync(CatalogSeed.Workspace, Key, "Wire contracts", "Frontend examples", cancellationToken);
        IndexFolder folder = await catalogs.CreateFolderAsync(CatalogSeed.Workspace, Key, "Sources", cancellationToken);
        UploadResult uploaded = await documents.UploadAsync(new(new("10000000-0000-0000-0000-000000000021"), new(CatalogSeed.Workspace, Key), folder.Id,
            "evidence.md", null, "Evidence", null, "# Evidence"), cancellationToken);
        return (folder.Id, uploaded.Receipt.DocumentId);
    }

    // A host that keeps its Index data in a database of its own, seeded with one workspace, and states every operation.
    private async Task<(ReferenceIndexHost Host, IndexTestApplication Application)> HostAsync(CancellationToken cancellationToken)
    {
        await TestDatabase.CreateAsync(Database, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(Database, cancellationToken: cancellationToken);
        var local = new IndexTestApplication(new IndexTestStore(Database, new SqliteWorkspaceCatalogQueryService(Database)));
        return (new(local.Catalogs, local.Documents, ConnectedIndex.Token, local.Dossiers) { Offered = IndexContractOperations.All }, local);
    }

    // Gives the call a progress token. The reports are read from the notifications, because the client stops forwarding
    // to this object once the call has its response.
    private sealed class IgnoredProgress : IProgress<ProgressNotificationValue>
    {
        public void Report(ProgressNotificationValue value)
        {
        }
    }
}
