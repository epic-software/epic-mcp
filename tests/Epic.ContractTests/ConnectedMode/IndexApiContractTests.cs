using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Index;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Modules.Index;
using Epic.Testing;
using Epic.Workspace.Data.Sql;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Holds the Index operations of connected mode to the fixtures of the Index API under
/// <c>tests/Contracts/index-api</c>: the requests they send, the answers a host gives and what local Epic makes of
/// each answer. A host replays the same fixtures against itself.
/// </summary>
/// <remarks>
/// Set <c>EPIC_REGENERATE_INDEX_API_FIXTURES=1</c> to write the numbered fixtures from the reference host again. The
/// fixtures whose names start with <c>stub-</c> are written by hand: a caller cannot make a host give those answers.
/// </remarks>
[Property("Boundary", "Contract")]
[Timeout(120_000)]
public sealed partial class IndexApiContractTests : IDisposable
{
    private const string Key = "wire";
    private static readonly Guid s_upload = new("10000000-0000-0000-0000-000000000021");
    private static readonly Guid s_secondUpload = new("10000000-0000-0000-0000-000000000022");
    private static readonly Guid s_passageUpload = new("10000000-0000-0000-0000-000000000023");
    private static readonly Guid s_folder = new("10000000-0000-0000-0000-000000000026");
    private static readonly Guid s_missingFolder = new("10000000-0000-0000-0000-00000000002f");
    private static readonly ModuleInvocation s_invocation = new(IndexFailures.DeniedMessage, IndexFailures.Classify);
    private static readonly CapabilityAuthorization s_everyAction = new(null);
    private readonly TemporaryDirectory _directory = new();

    // What the steps of the workflow observed, by the name of their fixture, and the placeholder of each value that the
    // host chose.
    private readonly JsonObject _observed = [];
    private readonly Dictionary<string, string> _generated = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _entityTags = new(StringComparer.Ordinal);

    private string Database => Path.Combine(_directory.Path, "epic.db");

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// The whole workflow exchanges exactly what the numbered fixtures record: first the first slice with its refusals
    /// and its lists in pages, then the operations that a host states, on the index that the first part left.
    /// </summary>
    /// <param name="cancellationToken">Cancels the workflow when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C12")]
    public async Task Workflow_AgainstTheReferenceHost_ExchangesWhatTheNumberedFixturesRecord(CancellationToken cancellationToken)
    {
        // Arrange
        await TestDatabase.CreateAsync(Database, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(Database, cancellationToken: cancellationToken);
        var local = new IndexTestApplication(new IndexTestStore(Database, new SqliteWorkspaceCatalogQueryService(Database)));
        var host = new ReferenceIndexHost(local.Catalogs, local.Documents, ConnectedIndex.Token, local.Dossiers)
        {
            Offered = IndexContractOperations.All
        };
        await using var index = new ConnectedIndex(host);
        // A page of one byte holds one entry, so a list of two entries arrives in two pages.
        await using var inSmallPages = new ConnectedIndex(host, pageBytes: 1);
        Task<JsonObject> StepAsync<T>(string name, bool writes, Func<Task<T>> call) => RecordAsync(host, name, writes, call);

        UploadCommand Upload(Guid uploadId, Guid folderId, string text) =>
            new(uploadId, new(CatalogSeed.Workspace, Key), folderId, "evidence.md", null, "Evidence", null, text);

        // Act
        await StepAsync("01-catalog-empty", false, () => index.Catalogs.CatalogAsync(cancellationToken));
        await StepAsync("02-create-index", true,
            () => index.Catalogs.CreateIndexAsync(CatalogSeed.Workspace, Key, "Wire contracts", "Frontend examples", cancellationToken));
        await StepAsync("03-create-index-again", true,
            () => index.Catalogs.CreateIndexAsync(CatalogSeed.Workspace, Key, "Wire contracts", "Frontend examples", cancellationToken));
        JsonObject folder = await StepAsync("04-create-folder", true,
            () => index.Catalogs.CreateFolderAsync(CatalogSeed.Workspace, Key, "Sources", cancellationToken));
        Guid folderId = folder["result"]!["id"]!.GetValue<Guid>();
        _generated.Add(folderId.ToString("D"), "{{folderId}}");
        await StepAsync("05-create-folder-in-missing-index", true,
            () => index.Catalogs.CreateFolderAsync(CatalogSeed.Workspace, "absent", "Sources", cancellationToken));
        await StepAsync("06-create-folder-invalid-name", true,
            () => index.Catalogs.CreateFolderAsync(CatalogSeed.Workspace, Key, "Sources/Nested", cancellationToken));
        JsonObject uploaded = await StepAsync("07-upload", true,
            () => index.Documents.UploadAsync(Upload(s_upload, folderId, "# Evidence"), cancellationToken));
        string documentId = uploaded["result"]!["receipt"]!["documentId"]!.GetValue<string>();
        _generated.Add(documentId, "{{documentId}}");
        await StepAsync("08-upload-again", true,
            () => index.Documents.UploadAsync(Upload(s_upload, folderId, "# Evidence"), cancellationToken));
        await StepAsync("09-upload-other-content", true,
            () => index.Documents.UploadAsync(Upload(s_upload, folderId, "# Other evidence"), cancellationToken));
        await StepAsync("10-upload-to-missing-folder", true,
            () => index.Documents.UploadAsync(Upload(s_secondUpload, s_missingFolder, "# Evidence"), cancellationToken));
        await StepAsync("11-sources", false, () => index.Catalogs.SourcesAsync(CatalogSeed.Workspace, Key, cancellationToken));
        await StepAsync("12-read-document", false,
            () => index.Documents.ReadMarkdownAsync(CatalogSeed.Workspace, Key, documentId, cancellationToken));
        await StepAsync("13-read-missing-document", false,
            () => index.Documents.ReadMarkdownAsync(CatalogSeed.Workspace, Key, "00000000", cancellationToken));
        await StepAsync("14-sources-of-missing-index", false,
            () => index.Catalogs.SourcesAsync(CatalogSeed.Workspace, "absent", cancellationToken));
        await StepAsync("15-catalog", false, () => index.Catalogs.CatalogAsync(cancellationToken));
        await PagesAsync(host, ["16-sources-first-page", "17-sources-last-page"], "{{sourcesCursor}}",
            () => inSmallPages.Catalogs.SourcesAsync(CatalogSeed.Workspace, Key, cancellationToken));
        await PagesAsync(host, ["18-catalog-first-page", "19-catalog-last-page"], "{{catalogCursor}}",
            () => inSmallPages.Catalogs.CatalogAsync(cancellationToken));
        await OtherCallerAsync(host, "20-catalog-without-page-size", HttpMethod.Get, "/api/index/catalog", null, cancellationToken);
        await OtherCallerAsync(host, "21-sources-after-unknown-place", HttpMethod.Get,
            $"/api/index/{CatalogSeed.Workspace:D}/{Key}/sources?maxBytes=1&after=nowhere", null, cancellationToken);
        // The document that the later parts read and cite comes in as any upload does. So a host that states the
        // original bytes or the dossiers replays them without the admission of a document under an ID.
        JsonObject passage = await StepAsync("21a-upload-passage", true, () => index.Documents.UploadAsync(
            new(s_passageUpload, new(CatalogSeed.Workspace, Key), folderId, "passage.md", Base64(PassageText), "Passage", null), cancellationToken));
        string passageId = passage["result"]!["receipt"]!["documentId"]!.GetValue<string>();
        _generated.Add(passageId, "{{passageId}}");
        await DocumentStepsBeyondTheFirstSliceAsync(host, index, documentId, passageId, cancellationToken);
        await DossierStepsAsync(host, index, inSmallPages, documentId, passageId, cancellationToken);
        // The host chooses the ticket and its expiry, so both stand as placeholders.
        JsonObject ticket = await StepAsync("60-issue-view-ticket", false, async () => await index.ViewAccess.IssueAsync(cancellationToken));
        Chosen(ticket["result"]!["ticket"], "{{viewTicket}}");
        Chosen(ticket["result"]!["expiresAt"], "{{viewTicketExpiresAt}}");

        // Assert
        // A cursor may hold an ID, so the longer value gets its placeholder first.
        JsonObject actual = JsonNode.Parse(_generated.OrderByDescending(static pair => pair.Key.Length).Aggregate(_observed.ToJsonString(),
            (text, pair) => text.Replace(pair.Key, pair.Value, StringComparison.Ordinal)))!.AsObject();
        if (Environment.GetEnvironmentVariable("EPIC_REGENERATE_INDEX_API_FIXTURES") == "1")
        {
            foreach ((string name, JsonNode? fixture) in actual)
            {
                await File.WriteAllTextAsync(Path.Combine(IndexApiExchange.Folder, name + ".json"), IndexApiExchange.Format(fixture!), cancellationToken);
            }
        }

        var stored = new JsonObject(actual.Select(step => KeyValuePair.Create(step.Key, (JsonNode?)IndexApiExchange.Read(step.Key))));
        await Assert.That(IndexApiExchange.Format(actual)).IsEqualTo(IndexApiExchange.Format(stored));
        await Assert.That(IndexApiExchange.Numbered()).IsEquivalentTo(actual.Select(step => step.Key));
    }

    /// <summary>
    /// An answer that only the pipeline of a host, a gateway or a failing store gives becomes the failure its fixture
    /// names, and the request is the one the fixture records.
    /// </summary>
    /// <param name="name">The name of the fixture.</param>
    /// <param name="cancellationToken">Cancels the call when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C12")]
    [MethodDataSource(nameof(StubFixtures))]
    public async Task Operation_AgainstAStubThatGivesAFixturesAnswer_SendsItsRequestAndReportsItsFailure(string name,
        CancellationToken cancellationToken)
    {
        // Arrange
        JsonObject fixture = IndexApiExchange.Read(name);
        JsonObject answer = fixture["answer"]!.AsObject();
        string contentType = answer["contentType"]?.GetValue<string>() ?? "application/json; charset=utf-8";
        string? body = answer["body"]?.ToJsonString() ?? answer["text"]?.GetValue<string>();
        Dictionary<string, string> headers = answer["headers"]?.AsObject()
            .ToDictionary(static header => header.Key, static header => header.Value!.GetValue<string>()) ?? [];
        ScriptedHost host = new ScriptedHost().Answer(answer["status"]!.GetValue<int>(), headers, body, contentType)
            .Answer(answer["status"]!.GetValue<int>(), headers, body, contentType);
        await using var index = new ConnectedIndex(host);
        string operation = fixture["operation"]!.GetValue<string>();

        // Act
        JsonObject outcome = operation switch
        {
            "sources" => await OutcomeAsync(false, () => index.Catalogs.SourcesAsync(CatalogSeed.Workspace, Key, cancellationToken)),
            "createIndex" => await OutcomeAsync(true,
                () => index.Catalogs.CreateIndexAsync(CatalogSeed.Workspace, Key, "Wire contracts", "Frontend examples", cancellationToken)),
            "createFolder" => await OutcomeAsync(true, () => index.Catalogs.CreateFolderAsync(CatalogSeed.Workspace, Key, "Sources", cancellationToken)),
            "upload" => await OutcomeAsync(true, () => index.Documents.UploadAsync(
                new(s_upload, new(CatalogSeed.Workspace, Key), s_folder, "evidence.md", null, "Evidence", null, "# Evidence"), cancellationToken)),
            _ => throw new InvalidOperationException($"Fixture {name} names the unknown operation {operation}.")
        };

        // Assert
        ReceivedRequest sent = host.Requests[0];
        var request = new JsonObject { ["method"] = sent.Method, ["path"] = sent.Address.AbsolutePath };
        if (IndexApiExchange.Query(sent.Address).ToArray() is { Length: > 0 } query)
        {
            request["query"] = new JsonObject(query.Select(static value => KeyValuePair.Create(value.Key, (JsonNode?)value.Single())));
        }

        if (sent.Body is not null)
        {
            request["body"] = JsonNode.Parse(sent.Body);
        }

        var actual = new JsonObject { ["operation"] = operation, ["request"] = request, ["answer"] = answer.DeepClone(), ["connector"] = outcome };
        await Assert.That(IndexApiExchange.Format(actual)).IsEqualTo(IndexApiExchange.Format(fixture));
    }

    /// <summary>
    /// Lists the fixtures that are written by hand.
    /// </summary>
    /// <returns>The names of the fixtures, without extension.</returns>
    public static IEnumerable<string> StubFixtures() =>
        Directory.EnumerateFiles(IndexApiExchange.Folder, "stub-*.json").Select(file => Path.GetFileNameWithoutExtension(file)).Order(StringComparer.Ordinal);

    private static string Base64(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text));

    // One call of local Epic and what it exchanged. A call beyond the first slice may ask first what the host offers,
    // so the exchange of the call is the last one.
    private async Task<JsonObject> RecordAsync<T>(ReferenceIndexHost host, string name, bool writes, Func<Task<T>> call)
    {
        JsonObject outcome = await OutcomeAsync(writes, call);
        IndexApiExchange exchange = host.Exchanges[^1];
        var request = (JsonObject)exchange.Request.DeepClone();
        var answer = (JsonObject)exchange.Answer.DeepClone();
        if (IndexApiExchange.TagPlaceholder(name) is { } placeholder)
        {
            string tag = answer["headers"]![IndexApiExchange.ETag]!.GetValue<string>();
            if (_entityTags.TryGetValue(placeholder, out string? held))
            {
                await Assert.That(request["headers"]![IndexApiExchange.IfNoneMatch]!.GetValue<string>()).IsEqualTo(held);
                await Assert.That(tag).IsEqualTo(held);
                request["headers"]![IndexApiExchange.IfNoneMatch] = placeholder;
            }
            else
            {
                _entityTags.Add(placeholder, tag);
            }

            answer["headers"]![IndexApiExchange.ETag] = placeholder;
        }
        _observed[name] = new JsonObject { ["request"] = request, ["answer"] = answer, ["connector"] = outcome };
        return outcome;
    }

    // A list that arrives in pages is one call of local Epic and one exchange a page. Each page is a fixture; what
    // local Epic makes of the list stands with the last one. The cursor a page names is chosen by the host.
    private async Task PagesAsync<T>(ReferenceIndexHost host, string[] names, string cursor, Func<Task<T>> call)
    {
        int before = host.Exchanges.Count;
        JsonObject outcome = await OutcomeAsync(false, call);
        IndexApiExchange[] pages = [.. host.Exchanges.Skip(before).Where(static exchange => exchange.Request["query"] is not null)];
        if (pages.Length != names.Length)
        {
            throw new InvalidOperationException($"The list arrived in {pages.Length} pages where {names.Length} fixtures are named.");
        }

        foreach ((string name, IndexApiExchange page) in names.Zip(pages))
        {
            _observed[name] = new JsonObject { ["request"] = page.Request, ["answer"] = page.Answer };
        }

        _observed[names[^1]]!["connector"] = outcome;
        _generated.Add(pages[0].Answer["body"]!["next"]!.GetValue<string>(), cursor);
    }

    // A request that local Epic does not send: what a host answers to another caller.
    private async Task OtherCallerAsync(ReferenceIndexHost host, string name, HttpMethod method, string address, string? json,
        CancellationToken cancellationToken)
    {
        using var caller = new HttpMessageInvoker(host, disposeHandler: false);
        using var request = new HttpRequestMessage(method, new Uri(new("https://epic.test"), address));
        request.Headers.Authorization = new("Bearer", ConnectedIndex.Token);
        if (json is not null)
        {
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        using HttpResponseMessage response = await caller.SendAsync(request, cancellationToken);
        IndexApiExchange exchange = host.Exchanges[^1];
        _observed[name] = new JsonObject { ["request"] = exchange.Request, ["answer"] = exchange.Answer };
    }

    // What local Epic makes of a call, in the terms every surface of the Index module reports: the result, or the
    // failure kind, its code and whether a write was stored. A throttle that named a time to wait states the seconds.
    private static async Task<JsonObject> OutcomeAsync<T>(bool writes, Func<Task<T>> call)
    {
        ModuleResult<T> made = await s_invocation.InvokeAsync(s_everyAction, [], writes, async () => await call());
        if (made is ModuleResult<T>.Succeeded succeeded)
        {
            return new JsonObject { ["result"] = JsonSerializer.SerializeToNode(succeeded.Value, ModuleContract.Json) };
        }

        var failed = (ModuleResult<T>.Failed)made;
        var outcome = new JsonObject
        {
            ["failure"] = failed.Failure.Failure.ToString(),
            ["code"] = failed.Failure.Code,
            ["writeOutcome"] = failed.Failure.WriteOutcome?.ToString()
        };
        if (failed.Cause is IndexThrottledException { RetryAfter: { } wait })
        {
            outcome["retryAfterSeconds"] = (int)wait.TotalSeconds;
        }

        return outcome;
    }
}
