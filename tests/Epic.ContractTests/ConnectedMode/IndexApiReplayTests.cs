using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Index;
using Epic.Testing;
using Epic.Workspace.Data.Sql;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Replays the numbered fixtures of the Index API as a host does, against a reference host that states a part of the
/// operations. Such a host replays the files of what it states and no others, and it can answer each of them as the
/// file holds: none of them reads what a file of another part stored.
/// </summary>
[Property("Boundary", "Contract")]
[Timeout(120_000)]
public sealed class IndexApiReplayTests : IDisposable
{
    private const string ContractFixture = "22-contract";

    // The document that only the admission of a document under an ID can store.
    private const string AdmittedDocument = "/documents/0000000a";
    private readonly TemporaryDirectory _directory = new();

    // What the host chose, by the placeholder that stands for it in the fixtures.
    private readonly Dictionary<string, string> _chosen = new(StringComparer.Ordinal);

    private string Database => Path.Combine(_directory.Path, "epic.db");

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    [Test]
    [EpicRequirement("REQ-C12")]
    [Arguments("the first slice")]
    [Arguments("original bytes")]
    [Arguments("dossier listings")]
    [Arguments("dossiers")]
    [Arguments("original bytes and dossiers")]
    [Arguments("admission")]
    [Arguments("view tickets")]
    [Arguments("everything")]
    public async Task Fixtures_OfTheOperationsThatAHostStates_AreAnsweredAsTheFilesHold(string parts, CancellationToken cancellationToken)
    {
        // Arrange
        await TestDatabase.CreateAsync(Database, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(Database, cancellationToken: cancellationToken);
        var local = new IndexTestApplication(new IndexTestStore(Database, new SqliteWorkspaceCatalogQueryService(Database)));
        IReadOnlyList<string> offered = OfferedWith(parts);
        using var host = new ReferenceIndexHost(local.Catalogs, local.Documents, ConnectedIndex.Token, local.Dossiers) { Offered = offered };
        using var caller = new HttpMessageInvoker(host, disposeHandler: false);
        string[] replayed = [.. IndexApiExchange.Numbered().Where(name => OperationsOf(name).All(operation => offered.Contains(operation)))];
        var stored = new JsonObject();
        var answered = new JsonObject();

        // Act
        foreach (string name in replayed)
        {
            JsonObject fixture = IndexApiExchange.Read(name);
            using HttpRequestMessage request = Request(Filled(fixture["request"]!));
            using HttpResponseMessage response = await caller.SendAsync(request, cancellationToken);
            JsonObject answer = host.Exchanges[^1].Answer;
            Learn(fixture["answer"], answer);
            answered[name] = answer;
            stored[name] = Filled(fixture["answer"]!);
            if (name == ContractFixture)
            {
                // The one answer that is the host's own: it states what it offers.
                stored[name]!["body"]!["operations"] = JsonSerializer.SerializeToNode(offered);
            }
        }

        // Assert
        await Assert.That(replayed.SelectMany(static name => OperationsOf(name)).Distinct()).IsEquivalentTo(offered);
        await Assert.That(IndexApiExchange.Format(answered)).IsEqualTo(IndexApiExchange.Format(stored));
    }

    private static IReadOnlyList<string> OfferedWith(string parts) => parts switch
    {
        "the first slice" => IndexContractOperations.FirstSlice,
        "original bytes" => [.. IndexContractOperations.FirstSlice, IndexContractOperations.ReadDocumentOriginal],
        "dossier listings" => [.. IndexContractOperations.FirstSlice, IndexContractOperations.ListDossiers],
        "dossiers" => [.. IndexContractOperations.All.Except([IndexContractOperations.AdmitDocument, IndexContractOperations.ReadDocumentOriginal])],
        "original bytes and dossiers" => [.. IndexContractOperations.All.Except([IndexContractOperations.AdmitDocument])],
        "admission" => [.. IndexContractOperations.FirstSlice, IndexContractOperations.AdmitDocument],
        "view tickets" => [.. IndexContractOperations.FirstSlice, IndexContractOperations.IssueViewTicket],
        "everything" => IndexContractOperations.All,
        _ => throw new InvalidOperationException($"No host is known with {parts}.")
    };

    // A read can depend on writes from earlier fixtures even when the host offers the read independently.
    private static IEnumerable<string> OperationsOf(string name)
    {
        JsonNode request = IndexApiExchange.Read(name)["request"]!;
        string path = request["path"]!.GetValue<string>();
        if (name == ContractFixture)
        {
            yield break;
        }

        string operation = OperationOf(request["method"]!.GetValue<string>(), path);
        yield return operation;
        if (operation == IndexContractOperations.ReadDocument && path.Contains(AdmittedDocument, StringComparison.Ordinal))
        {
            yield return IndexContractOperations.AdmitDocument;
        }

        if (operation is IndexContractOperations.UploadDossierSource or IndexContractOperations.ReadDossierPage
            or IndexContractOperations.ReadDossierSource)
        {
            yield return IndexContractOperations.SaveDossier;
        }
        else if (operation is IndexContractOperations.ReadDossier or IndexContractOperations.ReadDossierDraft
            or IndexContractOperations.ReadDossierActivity
            || operation == IndexContractOperations.ListDossiers && name != "33-dossiers-empty")
        {
            yield return IndexContractOperations.SaveDossier;
            yield return IndexContractOperations.UploadDossierSource;
        }
    }

    private static string OperationOf(string method, string path) => (method, path.Split('/')[3..]) switch
    {
        ("GET", ["catalog"]) => IndexContractOperations.Catalog,
        ("POST", ["view-tickets"]) => IndexContractOperations.IssueViewTicket,
        ("POST", [_]) => IndexContractOperations.CreateIndex,
        ("POST", [_, _, "folders"]) => IndexContractOperations.CreateFolder,
        ("GET", [_, _, "sources"]) => IndexContractOperations.Sources,
        ("PUT", [_, _, "uploads", _]) => IndexContractOperations.Upload,
        ("GET", [_, _, "documents", _]) => IndexContractOperations.ReadDocument,
        ("GET", [_, _, "documents", _, "original"]) => IndexContractOperations.ReadDocumentOriginal,
        ("PUT", [_, _, "documents", _]) => IndexContractOperations.AdmitDocument,
        ("GET", [_, _, "dossiers"]) => IndexContractOperations.ListDossiers,
        ("GET", [_, _, "dossiers", _]) => IndexContractOperations.ReadDossier,
        ("GET", [_, _, "dossiers", _, "draft"]) => IndexContractOperations.ReadDossierDraft,
        ("GET", [_, _, "dossiers", _, "activity"]) => IndexContractOperations.ReadDossierActivity,
        ("GET", [_, _, "dossiers", _, "revisions", _, "pages", _]) => IndexContractOperations.ReadDossierPage,
        ("GET", [_, _, "dossiers", _, "revisions", _, "sources", _]) => IndexContractOperations.ReadDossierSource,
        ("PUT", [_, _, "dossiers", _, "revisions", _]) => IndexContractOperations.SaveDossier,
        ("PUT", [_, _, "dossiers", _, "uploads", _]) => IndexContractOperations.UploadDossierSource,
        _ => throw new InvalidOperationException($"No operation is known for {method} {path}.")
    };

    private static HttpRequestMessage Request(JsonObject stored)
    {
        string query = string.Join('&', (stored["query"]?.AsObject() ?? []).Select(static value =>
            $"{Uri.EscapeDataString(value.Key)}={Uri.EscapeDataString(value.Value!.GetValue<string>())}"));
        string address = $"https://epic.test{stored["path"]!.GetValue<string>()}{(query.Length == 0 ? "" : $"?{query}")}";
        var request = new HttpRequestMessage(new(stored["method"]!.GetValue<string>()), new Uri(address));
        request.Headers.Authorization = new("Bearer", ConnectedIndex.Token);
        if (stored["headers"]?[IndexApiExchange.IfNoneMatch] is { } held)
        {
            request.Headers.Add(IndexApiExchange.IfNoneMatch, held.GetValue<string>());
        }

        if (stored["body"] is { } body)
        {
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        }

        return request;
    }

    // Puts the values that the host chose in the place of their placeholders.
    private JsonObject Filled(JsonNode stored) => JsonNode.Parse(_chosen.Aggregate(stored.ToJsonString(), static (text, value) =>
        text.Replace(value.Key, JsonEncodedText.Encode(value.Value).ToString(), StringComparison.Ordinal)))!.AsObject();

    // A placeholder stands where a whole value stands. The first answer that holds it tells what the host chose.
    private void Learn(JsonNode? stored, JsonNode? answered)
    {
        switch (stored, answered)
        {
            case (JsonObject placeholders, JsonObject values):
                foreach ((string member, JsonNode? placeholder) in placeholders)
                {
                    Learn(placeholder, values[member]);
                }

                break;
            case (JsonArray placeholders, JsonArray values):
                foreach ((JsonNode? placeholder, JsonNode? value) in placeholders.Zip(values))
                {
                    Learn(placeholder, value);
                }

                break;
            case (JsonValue placeholder, JsonValue value):
                if (placeholder.TryGetValue(out string? name) && name.StartsWith("{{", StringComparison.Ordinal) && value.TryGetValue(out string? chosen))
                {
                    _chosen.TryAdd(name, chosen);
                }

                break;
        }
    }
}
