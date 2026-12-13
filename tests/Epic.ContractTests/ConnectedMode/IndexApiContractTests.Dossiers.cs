using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Index;
using Epic.Index.Data.Remote.Api;
using Epic.Mcp;
using Epic.Testing;

namespace Epic.ContractTests.ConnectedMode;

// The steps of the workflow beyond the first slice, from fixture 22 on: what the host offers, a document under the ID
// it has elsewhere, its original bytes, the read of a text that did not change, and the dossiers.
public sealed partial class IndexApiContractTests
{
    private const string AdmittedId = "0000000a";
    private const string Passage = "An exact passage.";

    // A byte order mark and Windows line endings: what the text of a document leaves out or a copy could lose.
    private const string PassageText = "﻿# Passage\r\n" + Passage + "\r\n";
    private static readonly Guid s_dossier = new("10000000-0000-0000-0000-000000000030");
    private static readonly Guid s_firstRevision = new("10000000-0000-0000-0000-000000000031");
    private static readonly Guid s_otherRevision = new("10000000-0000-0000-0000-000000000032");
    private static readonly Guid s_uploadRevision = new("10000000-0000-0000-0000-000000000033");
    private static readonly Guid s_mainPage = new("10000000-0000-0000-0000-000000000034");
    private static readonly Guid s_subpage = new("10000000-0000-0000-0000-000000000035");
    private static readonly Guid s_statement = new("10000000-0000-0000-0000-000000000036");
    private static readonly Guid s_statementRevision = new("10000000-0000-0000-0000-000000000037");
    private static readonly Guid s_secondDossier = new("10000000-0000-0000-0000-000000000038");
    private static readonly Guid s_secondRevision = new("10000000-0000-0000-0000-000000000039");
    private static readonly Guid s_secondPage = new("10000000-0000-0000-0000-00000000003a");
    private static readonly Guid s_missing = new("10000000-0000-0000-0000-00000000003f");

    private async Task DocumentStepsBeyondTheFirstSliceAsync(ReferenceIndexHost host, ConnectedIndex index, string documentId, string passageId,
        CancellationToken cancellationToken)
    {
        Task<JsonObject> AdmitAsync(string name, string id, string folder, string fileName, string content) => RecordAsync(host, name, true,
            () => index.Documents.AdmitDocumentAsync(new(new(CatalogSeed.Workspace, Key), id, folder, fileName, "Passage", null, Base64(content)),
                cancellationToken));
        Task<JsonObject> OriginalAsync(string name, string id) => RecordAsync(host, name, false,
            () => index.Documents.ReadOriginalAsync(CatalogSeed.Workspace, Key, id, cancellationToken));

        await AdmitAsync("23-admit-document", AdmittedId, "Sources", "admitted.md", PassageText);
        // This is the first operation beyond the first slice, so local Epic asked just before it what the host offers.
        IndexApiExchange contract = host.Exchanges[^2];
        _observed["22-contract"] = new JsonObject { ["request"] = contract.Request, ["answer"] = contract.Answer };
        await AdmitAsync("24-admit-document-again", AdmittedId, "Sources", "admitted.md", PassageText);
        await AdmitAsync("25-admit-document-other-content", AdmittedId, "Sources", "admitted.md", "# Other passage");
        await AdmitAsync("26-admit-document-taken-filename", "0000000b", "Sources", "evidence.md", "# Other evidence");
        await AdmitAsync("27-admit-document-to-missing-folder", "0000000b", "Absent", "other.md", "# Other evidence");
        await AdmitAsync("28-admit-document-invalid-id", "Passage1", "Sources", "other.md", "# Other evidence");
        await OriginalAsync("29-read-document-original", passageId);
        await OriginalAsync("30-read-missing-document-original", "00000000");
        await RecordAsync(host, "31-read-admitted-document", false,
            () => index.Documents.ReadMarkdownAsync(CatalogSeed.Workspace, Key, AdmittedId, cancellationToken));
        // The text of step 12, which local Epic holds with the tag the host gave it.
        await RecordAsync(host, "32-read-document-unchanged", false,
            () => index.Documents.ReadMarkdownAsync(CatalogSeed.Workspace, Key, documentId, cancellationToken));
    }

    private async Task DossierStepsAsync(ReferenceIndexHost host, ConnectedIndex index, ConnectedIndex inSmallPages, string documentId,
        string passageId, CancellationToken cancellationToken)
    {
        Guid workspace = CatalogSeed.Workspace;
        IIndexDossiers dossiers = index.Dossiers;
        Task<JsonObject> ReadAsync<T>(string name, Func<Task<T>> call) => RecordAsync(host, name, false, call);
        Task<JsonObject> SaveAsync(string name, DossierDraft saved) => RecordAsync(host, name, true,
            () => dossiers.SaveDossierAsync(workspace, Key, saved, cancellationToken));
        Task<JsonObject> UploadAsync(string name, Guid dossier, Guid revision, string text) => RecordAsync(host, name, true,
            () => dossiers.UploadDossierSourceAsync(workspace, Key, dossier, revision, null, "notes.md", null, text, "Notes", null, cancellationToken));

        DossierDraft draft = Draft(Passage, passageId);
        await ReadAsync("33-dossiers-empty", () => dossiers.ListDossiersAsync(workspace, Key, cancellationToken));
        await SaveAsync("34-save-dossier", draft);
        await SaveAsync("35-save-dossier-again", draft);
        await SaveAsync("36-save-dossier-other-content", draft with { Title = "Other title" });
        await SaveAsync("37-save-dossier-behind-the-head", draft with { RevisionId = s_otherRevision });
        await SaveAsync("38-save-dossier-passage-not-in-source",
            Draft("A passage that the source does not hold.", passageId) with { RevisionId = s_otherRevision, ExpectedRevisionId = s_firstRevision });
        await OtherCallerAsync(host, "39-save-dossier-under-another-id", HttpMethod.Put,
            IndexApiPaths.DossierRevision(workspace, Key, s_dossier, s_otherRevision), JsonSerializer.Serialize(draft, ModuleContract.Json), cancellationToken);
        await UploadAsync("40-upload-dossier-source", s_dossier, s_uploadRevision, "# Notes");
        await UploadAsync("41-upload-dossier-source-again", s_dossier, s_uploadRevision, "# Notes");
        await UploadAsync("42-upload-dossier-source-other-content", s_dossier, s_uploadRevision, "# Other notes");
        // A revision ID that was never saved: one that was is refused as a conflict before the dossier is looked for.
        await UploadAsync("43-upload-source-to-missing-dossier", s_missing, s_otherRevision, "# Notes");
        await SaveAsync("44-save-second-dossier", new(s_secondDossier, s_secondRevision, null, "Second dossier", "", "No sources",
            new(s_secondPage, "Overview", "Sample text"), [], []));
        await ReadAsync("45-dossiers", () => dossiers.ListDossiersAsync(workspace, Key, cancellationToken));
        await PagesAsync(host, ["46-dossiers-first-page", "47-dossiers-last-page"], "{{dossiersCursor}}",
            () => inSmallPages.Dossiers.ListDossiersAsync(workspace, Key, cancellationToken));

        JsonObject read = await ReadAsync("48-read-dossier", () => dossiers.ReadDossierAsync(workspace, Key, s_dossier, null, cancellationToken));
        JsonNode head = read["result"]!;
        Chosen(head["mainPage"]!["revisionId"], "{{mainPageRevisionId}}");
        Chosen(head["subpages"]![0]!["revisionId"], "{{subpageRevisionId}}");
        Chosen(head["sources"]!.AsArray().Single(static source => source!["originalFileName"]!.GetValue<string>() == "notes.md")!["id"],
            "{{dossierSourceId}}");
        await ReadAsync("49-read-dossier-revision",
            () => dossiers.ReadDossierAsync(workspace, Key, s_dossier, s_firstRevision, cancellationToken));
        await ReadAsync("50-read-missing-dossier-revision",
            () => dossiers.ReadDossierAsync(workspace, Key, s_dossier, s_otherRevision, cancellationToken));
        await ReadAsync("51-read-dossier-page",
            () => dossiers.ReadDossierPageAsync(workspace, Key, s_dossier, s_firstRevision, s_subpage, cancellationToken));
        await ReadAsync("52-read-missing-dossier-page",
            () => dossiers.ReadDossierPageAsync(workspace, Key, s_dossier, s_firstRevision, s_missing, cancellationToken));
        await ReadAsync("53-read-dossier-source",
            () => dossiers.ReadDossierSourceAsync(workspace, Key, s_dossier, s_firstRevision, passageId, cancellationToken));
        await ReadAsync("54-read-source-that-is-not-attached",
            () => dossiers.ReadDossierSourceAsync(workspace, Key, s_dossier, s_firstRevision, documentId, cancellationToken));
        await ReadAsync("55-read-dossier-draft", () => dossiers.EditDossierAsync(workspace, Key, s_dossier, cancellationToken));
        await ReadAsync("56-read-draft-of-missing-dossier", () => dossiers.EditDossierAsync(workspace, Key, s_missing, cancellationToken));
        JsonObject activity = await ReadAsync("57-read-dossier-activity",
            () => dossiers.ReadDossierActivityAsync(workspace, Key, s_dossier, null, cancellationToken));
        Chosen(activity["result"]!["revisions"]![0]!["createdAtUtc"], "{{uploadSavedAt}}");
        Chosen(activity["result"]!["revisions"]![1]!["createdAtUtc"], "{{dossierSavedAt}}");
        await ReadAsync("58-read-dossier-activity-before",
            () => dossiers.ReadDossierActivityAsync(workspace, Key, s_dossier, 2, cancellationToken));
        await ReadAsync("59-read-dossier-activity-before-nothing",
            () => dossiers.ReadDossierActivityAsync(workspace, Key, s_dossier, 0, cancellationToken));
    }

    // Puts a placeholder where a value stands that the host chose. The value is looked for as JSON writes it, so the
    // offset of a time is found too.
    private void Chosen(JsonNode? value, string placeholder) =>
        _generated.Add(JsonEncodedText.Encode(value!.GetValue<string>()).ToString(), placeholder);

    // A main page that embeds one statement citing the uploaded passage, and one subpage.
    private static DossierDraft Draft(string passage, string sourceId) => new(s_dossier, s_firstRevision, null, "Contract dossier",
        "A dossier on a host", "One source",
        new(s_mainPage, "Overview", "Main body", [new(s_statementRevision, 4)]),
        [new(new(s_subpage, "Details", "Subpage body"), "For details.")],
        [sourceId],
        [new(s_statement, s_statementRevision, " claim",
            [new("Passage", "passage.md", passage, new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), DocumentId: sourceId)])]);
}
