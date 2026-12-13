using Epic.Index;
using Epic.Index.Domain;
using Epic.Index.Lists;
using Epic.Testing;

namespace Epic.UnitTests.IndexRemote;

/// <summary>
/// Checks, against a scripted host, the exact request that each operation beyond the first slice sends, and what it
/// makes of the answer.
/// </summary>
public sealed class RemoteIndexDossierRequestTests
{
    private const string Json = "application/json";
    private static readonly string s_dossier = $"{DossierWire.IndexAddress}/dossiers/{DossierWire.Dossier:D}";

    [Test]
    [EpicRequirement("REQ-C16")]
    public async Task ListDossiersAsync_AnswerInTwoPages_AsksForBothJoinsThemAndReportsEach(CancellationToken cancellationToken)
    {
        // Arrange
        // A host gives the pages in the order of the IDs. The list is in the order of the titles.
        DossierEntry other = DossierWire.Entry with { Id = DossierWire.Other, Title = "Analysis" };
        ScriptedHost host = DossierWire.Host().Answer(200, DossierWire.Json(new IndexDossiersPage([DossierWire.Entry], "o.1")))
            .Answer(200, DossierWire.Json(new IndexDossiersPage([other])));
        await using var index = new ConnectedIndex(host);
        var reports = new Reports();

        // Act
        IReadOnlyList<DossierEntry> listed = await ((IIndexDossierListProgress)index.Dossiers)
            .ListDossiersAsync(DossierWire.Workspace, DossierWire.Key, reports, cancellationToken);

        // Assert
        await Assert.That(listed).IsEquivalentTo([other, DossierWire.Entry], CollectionOrdering.Matching);
        await Assert.That(reports.Seen).IsEquivalentTo([new IndexListProgress(1, 1), new IndexListProgress(2, 2)]);
        await Assert.That(host.Requests.Skip(1)).IsEquivalentTo([
            Get($"{DossierWire.IndexAddress}/dossiers?maxBytes=4194304", Json),
            Get($"{DossierWire.IndexAddress}/dossiers?maxBytes=4194304&after=o.1", Json)]);
    }

    [Test]
    [EpicRequirement("REQ-C01")]
    [Arguments(false, "")]
    [Arguments(true, "?revision=40000000-0000-0000-0000-0000000000d2")]
    public async Task ReadDossierAsync_SendsAGetAndNamesARevisionOnlyWhenOneIsAsked(bool named, string query, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Answer(200, DossierWire.Json(DossierWire.Read));
        await using var index = new ConnectedIndex(host);

        // Act
        DossierRead read = await index.Dossiers.ReadDossierAsync(DossierWire.Workspace, DossierWire.Key, DossierWire.Dossier,
            named ? DossierWire.Revision : null, cancellationToken);

        // Assert
        await Assert.That(DossierWire.Json(read)).IsEqualTo(DossierWire.Json(DossierWire.Read));
        await Assert.That(host.Requests.Skip(1)).IsEquivalentTo([Get(s_dossier + query, Json)]);
    }

    [Test]
    [EpicRequirement("REQ-C01")]
    public async Task ReadDossierPageAsync_SendsAGetForThePageOfTheRevision(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Answer(200, DossierWire.Json(DossierWire.PageRead));
        await using var index = new ConnectedIndex(host);

        // Act
        DossierPageRead read = await index.Dossiers.ReadDossierPageAsync(DossierWire.Workspace, DossierWire.Key, DossierWire.Dossier,
            DossierWire.Revision, DossierWire.Page, cancellationToken);

        // Assert
        await Assert.That(DossierWire.Json(read)).IsEqualTo(DossierWire.Json(DossierWire.PageRead));
        await Assert.That(host.Requests.Skip(1)).IsEquivalentTo([
            Get($"{s_dossier}/revisions/{DossierWire.Revision:D}/pages/{DossierWire.Page:D}", Json)]);
    }

    [Test]
    [EpicRequirement("REQ-C01")]
    public async Task ReadDossierSourceAsync_ReadTwice_AsksForMarkdownAndNamesTheTagTheSecondTime(CancellationToken cancellationToken)
    {
        // Arrange
        Dictionary<string, string> tag = new() { ["ETag"] = "\"v1\"" };
        ScriptedHost host = DossierWire.Host().Answer(200, tag, "# Evidence", "text/markdown; charset=utf-8").Answer(304, tag);
        await using var index = new ConnectedIndex(host);
        Task<string> ReadAsync() => index.Dossiers.ReadDossierSourceAsync(DossierWire.Workspace, DossierWire.Key, DossierWire.Dossier,
            DossierWire.Revision, DossierWire.Document, cancellationToken);

        // Act
        string first = await ReadAsync();
        string second = await ReadAsync();

        // Assert
        ReceivedRequest request = Get($"{s_dossier}/revisions/{DossierWire.Revision:D}/sources/0123abcd", "text/markdown");
        await Assert.That((first, second)).IsEqualTo(("# Evidence", "# Evidence"));
        await Assert.That(host.Requests.Skip(1)).IsEquivalentTo([request, request]);
        await Assert.That(host.Headers[2].GetValueOrDefault("If-None-Match")).IsEqualTo("\"v1\"");
    }

    [Test]
    [EpicRequirement("REQ-C01")]
    public async Task EditDossierAsync_SendsAGetForTheDraft(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Answer(200, DossierWire.Json(DossierWire.Draft));
        await using var index = new ConnectedIndex(host);

        // Act
        DossierDraft draft = await index.Dossiers.EditDossierAsync(DossierWire.Workspace, DossierWire.Key, DossierWire.Dossier, cancellationToken);

        // Assert
        await Assert.That(DossierWire.Json(draft)).IsEqualTo(DossierWire.Json(DossierWire.Draft));
        await Assert.That(host.Requests.Skip(1)).IsEquivalentTo([Get($"{s_dossier}/draft", Json)]);
    }

    /// <summary>
    /// What an editor does with a draft: it changes the text, gives the result a new revision ID and saves it. The save
    /// names the revision that the draft was read at, so the host takes it as long as nobody saved in between.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C01")]
    public async Task EditDossierAsync_DraftThatIsChangedAndSaved_FollowsTheRevisionItWasReadAt(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Answer(200, DossierWire.Json(DossierWire.Draft))
            .Answer(200, DossierWire.Json(DossierWire.Entry with { RevisionId = DossierWire.Other, Title = "Plan B" }));
        await using var index = new ConnectedIndex(host);
        DossierDraft draft = await index.Dossiers.EditDossierAsync(DossierWire.Workspace, DossierWire.Key, DossierWire.Dossier, cancellationToken);

        // Act
        await index.Dossiers.SaveDossierAsync(DossierWire.Workspace, DossierWire.Key,
            draft with { RevisionId = DossierWire.Other, Title = "Plan B" }, cancellationToken);

        // Assert
        await Assert.That(host.Requests[^1].Body ?? "").Contains($"\"expectedRevisionId\":\"{DossierWire.Revision:D}\"");
    }

    [Test]
    [EpicRequirement("REQ-C01")]
    [Arguments(null, "")]
    [Arguments(5, "?before=5")]
    public async Task ReadDossierActivityAsync_SendsAGetAndNamesAPlaceOnlyWhenOneIsAsked(int? before, string query, CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Answer(200, DossierWire.Json(DossierWire.Activity));
        await using var index = new ConnectedIndex(host);

        // Act
        DossierActivityResult activity = await index.Dossiers.ReadDossierActivityAsync(DossierWire.Workspace, DossierWire.Key, DossierWire.Dossier,
            before, cancellationToken);

        // Assert
        await Assert.That(DossierWire.Json(activity)).IsEqualTo(DossierWire.Json(DossierWire.Activity));
        await Assert.That(host.Requests.Skip(1)).IsEquivalentTo([Get($"{s_dossier}/activity{query}", Json)]);
    }

    [Test]
    [EpicRequirement("REQ-C05")]
    public async Task SaveDossierAsync_PutsTheDraftUnderItsRevisionId(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Answer(200, DossierWire.Json(DossierWire.Entry));
        await using var index = new ConnectedIndex(host);

        // Act
        DossierEntry saved = await index.Dossiers.SaveDossierAsync(DossierWire.Workspace, DossierWire.Key, DossierWire.NewDraft, cancellationToken);

        // Assert
        await Assert.That(saved).IsEqualTo(DossierWire.Entry);
        await Assert.That(host.Requests.Skip(1)).IsEquivalentTo([Put($"{s_dossier}/revisions/{DossierWire.Revision:D}",
            """{"dossierId":"40000000-0000-0000-0000-0000000000d1","revisionId":"40000000-0000-0000-0000-0000000000d2","title":"Plan","description":"What to do","executiveSummary":"In short","mainPage":{"id":"40000000-0000-0000-0000-0000000000d3","title":"Overview","markdown":"Main ","embeds":[{"statementRevisionId":"40000000-0000-0000-0000-0000000000d4","offset":5}]},"subpages":[],"sourceIds":["0123abcd"],"statements":[{"id":"40000000-0000-0000-0000-0000000000d4","revisionId":"40000000-0000-0000-0000-0000000000d4","markdown":"Claim","sources":[{"title":"Evidence","locator":"evidence.md","documentId":"0123abcd","exactPassage":"A passage.","retrievedAt":"2026-12-01T00:00:00+00:00"}]}]}""")]);
    }

    [Test]
    [EpicRequirement("REQ-C05")]
    public async Task UploadDossierSourceAsync_PutsOnlyWhatThePersonSuppliedUnderTheUploadRevision(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Answer(200, DossierWire.Json(DossierWire.Entry));
        await using var index = new ConnectedIndex(host);

        // Act
        DossierEntry saved = await index.Dossiers.UploadDossierSourceAsync(DossierWire.Workspace, DossierWire.Key, DossierWire.Dossier,
            DossierWire.Revision, DossierWire.Other, "notes.md", null, "# Notes", null, "In short", cancellationToken);

        // Assert
        await Assert.That(saved).IsEqualTo(DossierWire.Entry);
        await Assert.That(host.Requests.Skip(1)).IsEquivalentTo([Put($"{s_dossier}/uploads/{DossierWire.Revision:D}",
            """{"folderId":"40000000-0000-0000-0000-0000000000df","fileName":"notes.md","contentText":"# Notes","executiveSummary":"In short"}""")]);
    }

    [Test]
    [EpicRequirement("REQ-C05")]
    public async Task AdmitDocumentAsync_PutsTheDocumentWithItsFolderByNameUnderItsId(CancellationToken cancellationToken)
    {
        // Arrange
        ScriptedHost host = DossierWire.Host().Answer(200, DossierWire.Json(new AdmitDocumentResult(DossierWire.DocumentEntry, true)));
        await using var index = new ConnectedIndex(host);

        // Act
        AdmitDocumentResult admitted = await index.Documents.AdmitDocumentAsync(DossierWire.Admit, cancellationToken);

        // Assert
        await Assert.That(admitted).IsEqualTo(new AdmitDocumentResult(DossierWire.DocumentEntry, true));
        await Assert.That(host.Requests.Skip(1)).IsEquivalentTo([Put($"{DossierWire.IndexAddress}/documents/0123abcd",
            """{"folder":"Sources","fileName":"evidence.md","title":"Evidence","contentBase64":"IyBFdmlkZW5jZQ=="}""")]);
    }

    [Test]
    [EpicRequirement("REQ-C01")]
    public async Task ReadOriginalAsync_GivesTheBytesAsTheHostSendsThemWithTheirByteOrderMark(CancellationToken cancellationToken)
    {
        // Arrange
        byte[] original = [0xEF, 0xBB, 0xBF, (byte)'#', (byte)'\r', (byte)'\n'];
        ScriptedHost host = DossierWire.Host().Answer(200, original, "application/octet-stream");
        await using var index = new ConnectedIndex(host);

        // Act
        byte[] read = await index.Documents.ReadOriginalAsync(DossierWire.Workspace, DossierWire.Key, DossierWire.Document, cancellationToken);

        // Assert
        await Assert.That(Convert.ToHexString(read)).IsEqualTo(Convert.ToHexString(original));
        await Assert.That(host.Requests.Skip(1)).IsEquivalentTo([
            Get($"{DossierWire.IndexAddress}/documents/0123abcd/original", "application/octet-stream")]);
    }

    [Test]
    [EpicRequirement("REQ-C08")]
    [Arguments("..")]
    [Arguments("")]
    public async Task ReadDossierSourceAsync_DocumentIdThatAPathResolvesAway_IsRefusedAndNothingIsSent(string documentId,
        CancellationToken cancellationToken)
    {
        // Arrange
        var host = new ScriptedHost();
        await using var index = new ConnectedIndex(host);

        // Act
        Func<Task> act = () => index.Dossiers.ReadDossierSourceAsync(DossierWire.Workspace, DossierWire.Key, DossierWire.Dossier,
            DossierWire.Revision, documentId, cancellationToken);

        // Assert
        IndexRuleException failure = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That((failure.Member, host.Requests.Count)).IsEqualTo(("documentId", 0));
    }

    private static ReceivedRequest Get(string address, string accept) =>
        new("GET", new Uri(address), "Bearer", ConnectedIndex.Token, null, null, accept);

    private static ReceivedRequest Put(string address, string body) =>
        new("PUT", new Uri(address), "Bearer", ConnectedIndex.Token, Json, body, Json);

    private sealed class Reports : IProgress<IndexListProgress>
    {
        internal List<IndexListProgress> Seen { get; } = [];

        public void Report(IndexListProgress value) => Seen.Add(value);
    }
}
