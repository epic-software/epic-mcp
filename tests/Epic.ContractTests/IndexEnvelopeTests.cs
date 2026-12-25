using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Index;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Testing;
using Epic.Workspace.Data.Sql;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests;

/// <summary>
/// Holds the fixtures that the shared frontend package publishes for every Index adapter to the answers of the tools.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class IndexEnvelopeTests : IDisposable
{
    private const string Evidence = "# Evidence\n\nThe pump ran for 40 hours.\n";
    private const string Claim = "The pump ran for 40 hours.";
    private readonly TemporaryDirectory _directory = new();

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// The reads of a stored index have the members and the values of the fixtures. The tools add the notice about third-party
    /// text, the storage and the numbers of a window, which the adapter of the app takes or passes on.
    /// </summary>
    /// <param name="cancellationToken">Cancels the arrangement when the test run stops.</param>
    [Test]
    [EpicRequirement("frontend-wire-payloads")]
    public async Task IndexTools_ReturnTheReadsOfTheSharedPackage(CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication.IndexToolCalls tools = await ArrangeAsync(cancellationToken);
        Guid workspaceId = CatalogSeed.Workspace;
        const string shortKey = "wire";
        Guid dossierId = Fixed(22);
        Dictionary<string, string> generated = new(StringComparer.Ordinal);
        _ = Call("index_create", new { workspaceId, shortKey, title = "Wire contracts", description = "Frontend examples" });
        _ = Call("index_create", new { workspaceId, shortKey = "empty", title = "Empty index", description = "Holds nothing yet" });
        Guid sources = Folder("Sources", 26);
        string evidence = Upload(sources, "evidence.md", Evidence, "Evidence", "", "7k2m9qxc");
        string log = Upload(Folder("Decisions", 27), "pump-log.md", Text(Fixture("text-whole")), "Pump log", "Two days of notes", "3f8h1wzt");
        DossierDraft first = new(dossierId, Fixed(33), null, "Pump test", "One claim and its source", "The pump holds for 40 hours.",
            new(Fixed(24), "Overview", "# Overview\n"), [], []);
        DossierDraft second = first with
        {
            RevisionId = Fixed(32),
            ExpectedRevisionId = Fixed(33),
            MainPage = new(Fixed(24), "Overview", "# Overview\n\n\n", [new(Fixed(31), 12)]),
            SourceIds = [evidence],
            Statements = [new(Fixed(30), Fixed(31), Claim, [new("Evidence", "evidence.md", Claim, new(2026, 1, 1, 8, 0, 0, TimeSpan.Zero),
                PublishedOn: new(2025, 11, 30), PassageLocation: "First paragraph", DocumentId: evidence)])]
        };
        DossierDraft third = second with
        {
            RevisionId = Fixed(23),
            ExpectedRevisionId = Fixed(32),
            Subpages = [new(new(Fixed(25), "Method", "# Method\n\nOne pump, one meter.\n"), "When you repeat the test")]
        };
        foreach (DossierDraft draft in new[] { first, second, third })
        {
            _ = Call("index_dossier_save", new { workspaceId, shortKey, draft });
        }

        var dossier = new { workspaceId, shortKey, dossierId };

        // Act and assert
        await Match("catalog", Call("index_catalog", new { }));
        await Match("sources", Call("index_sources", new { workspaceId, shortKey }));
        await Match("sources-empty", Call("index_sources", new { workspaceId, shortKey = "empty" }));
        await Match("document", Call("index_document_read", new { workspaceId, shortKey, documentId = evidence }));
        await Match("dossiers", Call("index_dossier_list", new { workspaceId, shortKey }));
        await Match("dossiers-empty", Call("index_dossier_list", new { workspaceId, shortKey = "empty" }));
        JsonObject read = Call("index_dossier_read", dossier);
        generated.Add(read["mainPage"]!["revisionId"]!.GetValue<string>(), Fixed(28).ToString("D"));
        generated.Add(read["subpages"]![0]!["revisionId"]!.GetValue<string>(), Fixed(29).ToString("D"));
        await Match("dossier", read);
        await Match("dossier-page", Call("index_dossier_page_read", new { workspaceId, shortKey, dossierId, revisionId = Fixed(23), pageId = Fixed(25) }));
        await Match("dossier-source", Call("index_dossier_source_read",
            new { workspaceId, shortKey, dossierId, revisionId = Fixed(23), documentId = evidence }));

        // The tool answers this short history in one page, and a revision of today has a time. The fixture lists the changes of a
        // revision in another order than the tool, and a reader gives that order no meaning.
        JsonObject activity = Fixture("dossier-activity"), last = Fixture("dossier-activity-last");
        last["revisions"]![0]!["createdAtUtc"] = "2026-01-01T09:30:00+00:00";
        await Equal("dossier-activity", Comparable(new JsonObject
        {
            ["revisions"] = new JsonArray([.. activity["revisions"]!.AsArray().Concat(last["revisions"]!.AsArray()).Select(row => row!.DeepClone())]),
            ["nextBeforeSequence"] = null
        }), Comparable(GatewayForm(Call("index_dossier_activity", dossier))));

        // A tool window ends after a line break where it can, so only the first and the last window stand at the places of the fixtures.
        // The first one leaves the character of two units whole, and the parts join to the whole text.
        await Match("text-window-1", LogFrom(0, 15));
        await Match("text-window-3", LogFrom(29, 15));
        StringBuilder text = new();
        for (int? offset = 0; offset is { } next;)
        {
            JsonObject part = LogFrom(next, 15);
            text.Append(Text(part));
            offset = part["window"]!["nextOffset"]?.GetValue<int>();
        }

        await Assert.That(text.ToString()).IsEqualTo(Text(Fixture("text-whole")));

        JsonObject LogFrom(int offset, int limit) => Call("index_document_read", new { workspaceId, shortKey, documentId = log, offset, limit });

        JsonObject Call(string name, object arguments)
        {
            CallToolResult result = tools.Call(name, arguments, cancellationToken);
            return result.IsError == true
                ? throw new InvalidOperationException(string.Join(" ", result.Content.OfType<TextContentBlock>().Select(block => block.Text)))
                : JsonNode.Parse(result.StructuredContent!.Value.GetRawText())!.AsObject();
        }

        Guid Folder(string name, int suffix)
        {
            Guid id = Call("index_folder_create", new { workspaceId, shortKey, name })["id"]!.GetValue<Guid>();
            generated.Add(id.ToString("D"), Fixed(suffix).ToString("D"));
            return id;
        }

        string Upload(Guid folderId, string fileName, string contentText, string title, string description, string fixedId)
        {
            string id = Call("index_upload", new { uploadId = Guid.NewGuid(), workspaceId, shortKey, folderId, fileName, contentText, title, description })
                ["receipt"]!["documentId"]!.GetValue<string>();
            generated.Add(id, fixedId);
            return id;
        }

        Task Match(string fixture, JsonObject answer)
        {
            string named = generated.Aggregate(GatewayForm(answer).ToJsonString(), (json, id) => json.Replace(id.Key, id.Value, StringComparison.Ordinal));
            return Equal(fixture, Fixture(fixture), JsonNode.Parse(named)!);
        }
    }

    /// <summary>
    /// The package publishes the write answers that the tests of the tools captured, so an adapter that writes is held to them too.
    /// </summary>
    /// <param name="fixture">The name of the file in the package.</param>
    /// <param name="tool">The tool that gave the answer.</param>
    [Test]
    [EpicRequirement("frontend-wire-payloads")]
    [Arguments("create-index", "index_create")]
    [Arguments("create-folder", "index_folder_create")]
    [Arguments("upload", "index_upload")]
    [Arguments("dossier-draft", "index_dossier_draft_read")]
    [Arguments("save-dossier", "index_dossier_save")]
    [Arguments("upload-source", "index_dossier_upload")]
    [Arguments("request-summary", "index_document_summary_request")]
    [Arguments("summary-status", "index_document_summary_status")]
    public async Task SharedPackage_PublishesTheCapturedAnswersOfTheWrites(string fixture, string tool)
    {
        string captured = await File.ReadAllTextAsync(Path.Combine(RepositoryPaths.Root, "tests", "Payloads", tool, "seeded.json"));

        await Equal(fixture, JsonNode.Parse(captured)!, Fixture(fixture));
    }

    private static Guid Fixed(int suffix) => new($"10000000-0000-0000-0000-{suffix:D12}");

    private static string Text(JsonObject part) => part["markdown"]!.GetValue<string>();

    private static JsonObject Fixture(string name) => JsonNode.Parse(File.ReadAllText(
        Path.Combine(RepositoryPaths.Root, "src", "web-features", "knowledge-index", "fixtures", name + ".json")))!.AsObject();

    private static async Task Equal(string name, JsonNode expected, JsonNode actual) =>
        await Assert.That(JsonNode.DeepEquals(expected, actual)).IsTrue()
            .Because($"The answer for {name} differs. Expected {expected.ToJsonString()}; received {actual.ToJsonString()}");

    /// <summary>
    /// Leaves out what only the tools add: the notice, the storage and every member of a window but the next offset.
    /// </summary>
    private static JsonObject GatewayForm(JsonObject answer)
    {
        JsonObject form = answer.DeepClone().AsObject();
        _ = form.Remove("dataNotice");
        _ = form.Remove("storage");
        foreach (JsonObject? holder in new[] { form, form["mainPage"] as JsonObject })
        {
            if (holder?["window"] is JsonObject window)
            {
                holder["window"] = new JsonObject { ["nextOffset"] = window["nextOffset"]?.DeepClone() };
            }
        }

        return form;
    }

    /// <summary>
    /// A history without the times of the run, with the changes of each revision by kind.
    /// </summary>
    private static JsonNode Comparable(JsonObject history)
    {
        JsonNode value = JsonNode.Parse(WebPayload.Normalize(JsonSerializer.SerializeToElement(history), new Dictionary<string, string>()).GetRawText())!;
        foreach (JsonNode? revision in value["revisions"]!.AsArray())
        {
            revision!["changes"] = new JsonArray([.. revision["changes"]!.AsArray()
                .OrderBy(change => change!["kind"]!.GetValue<string>(), StringComparer.Ordinal).Select(change => change!.DeepClone())]);
        }

        return value;
    }

    private async Task<IndexTestApplication.IndexToolCalls> ArrangeAsync(CancellationToken cancellationToken)
    {
        string database = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(database, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(database, cancellationToken: cancellationToken);
        return new IndexTestApplication(new IndexTestStore(database, new SqliteWorkspaceCatalogQueryService(database))).Tools(new CapabilityAuthorization(null));
    }
}
