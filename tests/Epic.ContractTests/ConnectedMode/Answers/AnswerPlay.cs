using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Epic.Index;
using Epic.Testing;

namespace Epic.ContractTests.ConnectedMode.Answers;

/// <summary>
/// Plays the recorded good answer of one operation to local Epic.
/// </summary>
/// <param name="Exchange">The recorded exchange.</param>
/// <param name="Writes">Whether the host stores something.</param>
/// <param name="AsksForTheContract">Whether local Epic asks first what the host offers.</param>
/// <param name="Call">The call that sends the request of the exchange.</param>
internal sealed partial record AnswerPlay(string Exchange, bool Writes, bool AsksForTheContract,
    Func<ConnectedIndex, CancellationToken, Task> Call)
{
    private const string Key = "wire";
    private const string DocumentId = "0123abcd";
    private static readonly Guid s_workspace = CatalogSeed.Workspace;
    private static readonly Guid s_generated = new("30000000-0000-0000-0000-000000000001");
    private static readonly Guid s_upload = new("10000000-0000-0000-0000-000000000021");
    private static readonly Guid s_dossier = new("10000000-0000-0000-0000-000000000030");
    private static readonly Guid s_firstRevision = new("10000000-0000-0000-0000-000000000031");
    private static readonly Guid s_head = new("10000000-0000-0000-0000-000000000033");
    private static readonly Guid s_subpage = new("10000000-0000-0000-0000-000000000035");

    /// <summary>
    /// A value for each member that no recorded answer gives one, so that the member can be changed too.
    /// </summary>
    internal static IReadOnlyDictionary<string, JsonNode> Samples { get; } = new Dictionary<string, JsonNode>
    {
        ["parentPageId"] = "10000000-0000-0000-0000-000000000034",
        ["nextBeforeSequence"] = 1,
        ["publication"] = "Research notes",
        ["publishedOn"] = "2026-12-01",
        ["passageLocation"] = "Chapter 2"
    };

    /// <summary>
    /// The operations whose good answer is a JSON record, each with its exchange.
    /// </summary>
    internal static IReadOnlyDictionary<string, AnswerPlay> All { get; } = new Dictionary<string, AnswerPlay>
    {
        [IndexContractOperations.Catalog] = Read("15-catalog", static (index, token) => index.Catalogs.CatalogAsync(token)) with { AsksForTheContract = false },
        [IndexContractOperations.Sources] = Read("11-sources", static (index, token) => index.Catalogs.SourcesAsync(s_workspace, Key, token))
            with
        { AsksForTheContract = false },
        [IndexContractOperations.CreateIndex] = Write("02-create-index",
            static (index, token) => index.Catalogs.CreateIndexAsync(s_workspace, Key, "Wire contracts", "Frontend examples", token)) with
        { AsksForTheContract = false },
        [IndexContractOperations.CreateFolder] = Write("04-create-folder",
            static (index, token) => index.Catalogs.CreateFolderAsync(s_workspace, Key, "Sources", token)) with
        { AsksForTheContract = false },
        [IndexContractOperations.Upload] = Write("07-upload", static (index, token) => index.Documents.UploadAsync(
            new(s_upload, new(s_workspace, Key), s_generated, "evidence.md", null, "Evidence", null, "# Evidence"), token)) with
        { AsksForTheContract = false },
        [IndexContractOperations.ListDossiers] = Read("45-dossiers", static (index, token) => index.Dossiers.ListDossiersAsync(s_workspace, Key, token)),
        [IndexContractOperations.ReadDossier] = Read("49-read-dossier-revision",
            static (index, token) => index.Dossiers.ReadDossierAsync(s_workspace, Key, s_dossier, s_firstRevision, token)),
        [IndexContractOperations.ReadDossierPage] = Read("51-read-dossier-page",
            static (index, token) => index.Dossiers.ReadDossierPageAsync(s_workspace, Key, s_dossier, s_firstRevision, s_subpage, token)),
        [IndexContractOperations.ReadDossierDraft] = Read("55-read-dossier-draft",
            static (index, token) => index.Dossiers.EditDossierAsync(s_workspace, Key, s_dossier, token)),
        [IndexContractOperations.ReadDossierActivity] = Read("57-read-dossier-activity",
            static (index, token) => index.Dossiers.ReadDossierActivityAsync(s_workspace, Key, s_dossier, null, token)),
        [IndexContractOperations.SaveDossier] = Write("34-save-dossier", static (index, token) => index.Dossiers.SaveDossierAsync(s_workspace, Key,
            new(s_dossier, s_firstRevision, null, "Contract dossier", "A dossier on a host", "One source", new(Guid.NewGuid(), "Overview", "Main body"), [], []), token)),
        [IndexContractOperations.UploadDossierSource] = Write("40-upload-dossier-source", static (index, token) => index.Dossiers.UploadDossierSourceAsync(
            s_workspace, Key, s_dossier, s_head, null, "notes.md", null, "# Notes", "Notes", null, token)),
        [IndexContractOperations.AdmitDocument] = Write("23-admit-document", static (index, token) => index.Documents.AdmitDocumentAsync(
            new(new(s_workspace, Key), "0000000a", "Sources", "admitted.md", "Passage", null,
                IndexApiExchange.Read("23-admit-document")["request"]!["body"]!["contentBase64"]!.GetValue<string>()), token)),
        [IndexContractOperations.IssueViewTicket] = Read("60-issue-view-ticket", static (index, token) => index.ViewAccess.IssueAsync(token).AsTask())
    };

    /// <summary>
    /// Reads the recorded answer, with a value in place of each placeholder and of each member that is null.
    /// </summary>
    /// <returns>A new copy of the answer.</returns>
    internal JsonObject Answer()
    {
        string recorded = IndexApiExchange.Read(Exchange)["answer"]!["body"]!.ToJsonString();
        JsonObject answer = JsonNode.Parse(Placeholder().Replace(recorded, static placeholder => ValueOf(placeholder.Groups["name"].Value)))!.AsObject();
        Fill(answer);

        // A draft leaves this member out for a page at the top level, and no recorded one has a page below another.
        if (Exchange == "55-read-dossier-draft")
        {
            answer["subpages"]![0]!["parentPageId"] = Samples["parentPageId"].DeepClone();
        }

        return answer;
    }

    private static AnswerPlay Read(string exchange, Func<ConnectedIndex, CancellationToken, Task> call) => new(exchange, false, true, call);

    private static AnswerPlay Write(string exchange, Func<ConnectedIndex, CancellationToken, Task> call) => new(exchange, true, true, call);

    private static string ValueOf(string placeholder) => placeholder switch
    {
        "folderId" => s_generated.ToString("D"),
        "documentId" or "passageId" => DocumentId,
        "dossierSourceId" => "0123abce",
        "viewTicket" => "view-ticket_0123456789abcdefghij",
        // A ticket is used only while it is valid, so its expiry lies ahead of the clock of the test.
        "viewTicketExpiresAt" => DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds())
            .ToString("yyyy-MM-dd'T'HH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture),
        _ when placeholder.EndsWith("RevisionId", StringComparison.Ordinal) => "30000000-0000-0000-0000-000000000002",
        _ when placeholder.EndsWith("SavedAt", StringComparison.Ordinal) => "2026-12-13T12:00:00+00:00",
        _ => throw new InvalidOperationException($"Give the placeholder {placeholder} a value.")
    };

    private static void Fill(JsonNode? node)
    {
        if (node is JsonArray list)
        {
            foreach (JsonNode? element in list)
            {
                Fill(element);
            }
        }
        else if (node is JsonObject record)
        {
            foreach ((string name, JsonNode? value) in record.ToArray())
            {
                if (value is null && Samples.TryGetValue(name, out JsonNode? sample))
                {
                    record[name] = sample.DeepClone();
                }
                else
                {
                    Fill(value);
                }
            }
        }
    }

    [GeneratedRegex(@"\{\{(?<name>\w+)\}\}")]
    private static partial Regex Placeholder();
}
