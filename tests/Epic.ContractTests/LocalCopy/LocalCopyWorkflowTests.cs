using System.Text;
using System.Text.Json;
using Epic.ContractTests.ConnectedMode;
using Epic.ContractTests.IndexPublishing;
using Epic.Index;
using Epic.Testing;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.LocalCopy;

/// <summary>
/// Follows an index between this PC and the host over two real databases, the reference host and the tools a caller
/// uses: what is compared, fetched, changed and published, and what must never happen on the way.
/// </summary>
[Property("Requirement", "index-local-copy")]
public sealed class LocalCopyWorkflowTests
{
    private const string Key = "published";
    private const string Accept = "accept";
    private const string Decline = "decline";
    private static readonly Guid s_dossier = new("30000000-0000-0000-0000-000000000001");
    private static readonly Guid s_first = new("30000000-0000-0000-0000-000000000011");
    private static readonly Guid s_onThisPc = new("30000000-0000-0000-0000-000000000012");
    private static readonly Guid s_onTheHost = new("30000000-0000-0000-0000-000000000013");
    private static readonly Guid s_page = new("30000000-0000-0000-0000-000000000021");

    // A byte order mark and Windows line endings: a copy that went through text would lose the first and change its size.
    private static readonly byte[] s_evidence = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("# Evidence\r\n\r\nMeasured on the host.\r\n")];

    // Other content of the same size: the ID and the size of a document do not tell it from the evidence.
    private static readonly byte[] s_otherEvidence = [.. s_evidence[..^3], .. "!\r\n"u8];

    private static string Index => IndexAddress.OfIndex(CatalogSeed.Workspace, Key);

    private static string Dossier => IndexAddress.OfDossier(CatalogSeed.Workspace, Key, s_dossier);

    /// <summary>
    /// Requires that a comparison and a preview leave every row of both databases as it was.
    /// </summary>
    [Test]
    public async Task Compare_WithDifferencesOnBothSides_ChangesNothingOnThisPcAndNothingOnTheHost(CancellationToken cancellationToken)
    {
        // Arrange
        await using PairedInstallation sut = await PairedInstallation.StartAsync(Accept, cancellationToken);
        await SeedAsync(sut.OnTheHost, "host.md", cancellationToken);
        await SeedAsync(sut.OnThisPc, "pc.md", cancellationToken);
        string pc = await sut.ContentAsync(onTheHost: false, cancellationToken);
        string host = await sut.ContentAsync(onTheHost: true, cancellationToken);

        // Act
        CallToolResult compared = await CompareAsync(sut, cancellationToken);
        JsonElement preview = await sut.AskAsync("index_publish_preview", new { address = Index }, cancellationToken);

        // Assert
        await Assert.That(compared.IsError ?? false).IsFalse();
        await Assert.That(States(compared)).Contains("onlyLocal");
        await Assert.That(States(compared)).Contains("onlyOnHost");
        await Assert.That(preview.GetProperty("plan").GetString()).IsNotNull();
        await Assert.That(sut.Network.Writes).IsEqualTo(0);
        await Assert.That(await sut.ContentAsync(onTheHost: false, cancellationToken)).IsEqualTo(pc);
        await Assert.That(await sut.ContentAsync(onTheHost: true, cancellationToken)).IsEqualTo(host);
    }

    /// <summary>
    /// Requires that a publish reaches the host with no write when the person says no, and when the client cannot ask.
    /// </summary>
    /// <param name="answer">What the person answers, or <see langword="null"/> for a client that cannot ask.</param>
    /// <param name="code">The code of the refusal.</param>
    [Test]
    [Arguments(Decline, "declined")]
    [Arguments(null, "cannot_ask")]
    public async Task Publish_WithoutTheYesOfThePerson_SendsNothing(string? answer, string code, CancellationToken cancellationToken)
    {
        // Arrange
        await using PairedInstallation sut = await PairedInstallation.StartAsync(answer, cancellationToken);
        await SeedAsync(sut.OnThisPc, "pc.md", cancellationToken);
        string host = await sut.ContentAsync(onTheHost: true, cancellationToken);

        // Act
        JsonElement receipt = await PublishAsync(sut, Index, publishMine: false, cancellationToken);

        // Assert
        await Assert.That(receipt.GetProperty("code").GetString()).IsEqualTo(code);
        await Assert.That(sut.Network.Writes).IsEqualTo(0);
        await Assert.That(await sut.ContentAsync(onTheHost: true, cancellationToken)).IsEqualTo(host);
    }

    /// <summary>
    /// Publishes an index with a folder, a document and a dossier, and requires the same bytes and the same revision
    /// on the host, a comparison that finds no difference afterwards, and a repeat that asks nobody and sends nothing.
    /// </summary>
    [Test]
    public async Task Publish_OfAnIndexThatIsOnlyOnThisPc_LeavesNoDifference(CancellationToken cancellationToken)
    {
        // Arrange
        await using PairedInstallation sut = await PairedInstallation.StartAsync(Accept, cancellationToken);
        string document = await SeedAsync(sut.OnThisPc, "evidence.md", cancellationToken);
        JsonElement preview = await sut.AskAsync("index_publish_preview", new { address = Index }, cancellationToken);
        string plan = preview.GetProperty("plan").GetString()!;

        // Act
        JsonElement receipt = await sut.AskAsync("index_publish", new { plan }, cancellationToken);
        int sent = sut.Network.Writes;
        JsonElement repeat = await sut.AskAsync("index_publish", new { plan }, cancellationToken);

        // Assert
        await Assert.That(receipt.GetProperty("outcome").GetString()).IsEqualTo("applied");
        await Assert.That(repeat.GetProperty("outcome").GetString()).IsEqualTo("already_applied");
        await Assert.That(repeat.GetProperty("requestId").GetString()).IsEqualTo(receipt.GetProperty("requestId").GetString());
        await Assert.That(sut.Network.Writes).IsEqualTo(sent);
        await Assert.That(sut.Server.Asked.Count).IsEqualTo(1);
        await Assert.That(await sut.OnTheHost.Documents.ReadOriginalAsync(CatalogSeed.Workspace, Key, document, cancellationToken))
            .IsEquivalentTo(s_evidence);
        DossierRead published = await sut.OnTheHost.Dossiers.ReadDossierAsync(CatalogSeed.Workspace, Key, s_dossier, null, cancellationToken);
        await Assert.That(published.Dossier.RevisionId).IsEqualTo(s_first);
        await Assert.That(States(await CompareAsync(sut, cancellationToken)).Distinct()).IsEquivalentTo(["same"]);
        JsonElement again = await sut.AskAsync("index_publish_preview", new { address = Index }, cancellationToken);
        await Assert.That(again.TryGetProperty("plan", out _)).IsFalse();
    }

    /// <summary>
    /// Stops the host after each number of writes a publish can make, publishes the rest, and requires that the host
    /// then holds each thing once.
    /// </summary>
    /// <param name="writes">How many writes reach the host before it stops.</param>
    [Test]
    [Arguments(1)]
    [Arguments(2)]
    [Arguments(3)]
    public async Task Publish_RunAgainAfterItStopped_CreatesNothingTwice(int writes, CancellationToken cancellationToken)
    {
        // Arrange
        await using PairedInstallation sut = await PairedInstallation.StartAsync(Accept, cancellationToken);
        string document = await SeedAsync(sut.OnThisPc, "evidence.md", cancellationToken);
        JsonElement preview = await sut.AskAsync("index_publish_preview", new { address = Index }, cancellationToken);
        // The index, its folder, the document and the dossier are four writes. The host stops answering after the chosen number.
        sut.Network.WritesBeforeStop = writes;

        // Act
        JsonElement stopped = await sut.AskAsync("index_publish", new { plan = preview.GetProperty("plan").GetString() }, cancellationToken);
        sut.Network.Reset();
        JsonElement finished = await PublishAsync(sut, Index, publishMine: false, cancellationToken);

        // Assert
        await Assert.That(stopped.GetProperty("outcome").GetString()).IsEqualTo("partly_applied");
        await Assert.That(finished.GetProperty("outcome").GetString()).IsEqualTo("applied");
        IndexSources sources = await sut.OnTheHost.Catalogs.SourcesAsync(CatalogSeed.Workspace, Key, cancellationToken);
        await Assert.That(sources.Folders.Count).IsEqualTo(1);
        await Assert.That(sources.Documents.Select(held => held.Id)).IsEquivalentTo([document]);
        IReadOnlyList<DossierEntry> dossiers = await sut.OnTheHost.Dossiers.ListDossiersAsync(CatalogSeed.Workspace, Key, cancellationToken);
        await Assert.That(dossiers.Select(held => held.RevisionId)).IsEquivalentTo([s_first]);
        await Assert.That(States(await CompareAsync(sut, cancellationToken)).Distinct()).IsEquivalentTo(["same"]);
    }

    /// <summary>
    /// Requires that a host of the first six operations gets no part of an index: it cannot take a document, so the
    /// preview is refused and no empty index is left there.
    /// </summary>
    [Test]
    public async Task Publish_ToAHostOfTheFirstSliceAlone_IsRefusedAndMakesNoIndexThere(CancellationToken cancellationToken)
    {
        // Arrange
        await using PairedInstallation sut =
            await PairedInstallation.StartAsync(Accept, cancellationToken, offered: IndexContractOperations.FirstSlice);
        await SeedAsync(sut.OnThisPc, "evidence.md", cancellationToken);
        string host = await sut.ContentAsync(onTheHost: true, cancellationToken);

        // Act
        CallToolResult preview = await sut.Server.CallAsync("index_publish_preview", new { address = Index }, cancellationToken);

        // Assert
        await Assert.That(preview.IsError ?? false).IsTrue();
        await Assert.That(ConnectedIndexServer.FailureOf(preview).Kind).IsEqualTo("Validation");
        await Assert.That(ConnectedIndexServer.MessageOf(preview)).Contains("does not offer it");
        await Assert.That(sut.Network.Writes).IsEqualTo(0);
        await Assert.That(await sut.ContentAsync(onTheHost: true, cancellationToken)).IsEqualTo(host);
    }

    /// <summary>
    /// The host takes requests up to a size. A larger document is left with its name and the reason, what else was
    /// sent stays, and after the limit is gone a new preview sends the document alone.
    /// </summary>
    [Test]
    public async Task Publish_OfADocumentLargerThanTheHostTakes_NamesItAndSendsTheRest(CancellationToken cancellationToken)
    {
        // Arrange
        await using PairedInstallation sut = await PairedInstallation.StartAsync(Accept, cancellationToken);
        await SeedAsync(sut.OnThisPc, "evidence.md", cancellationToken);
        await AddLargeDocumentAsync(sut.OnThisPc, cancellationToken);
        sut.Network.LargestBodyBytes = 4096;

        // Act
        JsonElement first = await PublishAsync(sut, Index, publishMine: false, cancellationToken);
        JsonElement alone = await PublishAsync(sut, Index, publishMine: false, cancellationToken);
        sut.Network.Reset();
        JsonElement finished = await PublishAsync(sut, Index, publishMine: false, cancellationToken);

        // Assert
        await Assert.That((first.GetProperty("outcome").GetString(), first.GetProperty("code").GetString())).IsEqualTo(("partly_applied", "rule_violated"));
        await Assert.That(first.GetProperty("message").GetString()).StartsWith("Not everything was sent. large.md: ").And.Contains("too large");
        await Assert.That((alone.GetProperty("outcome").GetString(), alone.GetProperty("code").GetString())).IsEqualTo(("rejected", "rule_violated"));
        await Assert.That(finished.GetProperty("outcome").GetString()).IsEqualTo("applied");
        await Assert.That(sut.Network.Writes).IsEqualTo(1);
        await Assert.That(States(await CompareAsync(sut, cancellationToken)).Distinct()).IsEquivalentTo(["same"]);
    }

    /// <summary>
    /// The host throttles halfway. The publish stops, says what was sent and how long to wait, and the rest goes with
    /// a new preview without anything twice.
    /// </summary>
    [Test]
    public async Task Publish_ThatTheHostThrottlesHalfway_SaysHowLongToWaitAndTheRestFollows(CancellationToken cancellationToken)
    {
        // Arrange
        await using PairedInstallation sut = await PairedInstallation.StartAsync(Accept, cancellationToken);
        await SeedAsync(sut.OnThisPc, "evidence.md", cancellationToken);
        sut.Network.WritesBeforeThrottle = 2;

        // Act
        JsonElement stopped = await PublishAsync(sut, Index, publishMine: false, cancellationToken);
        sut.Network.Reset();
        JsonElement finished = await PublishAsync(sut, Index, publishMine: false, cancellationToken);

        // Assert
        await Assert.That((stopped.GetProperty("outcome").GetString(), stopped.GetProperty("code").GetString(), stopped.GetProperty("retry").GetString()))
            .IsEqualTo(("partly_applied", "budget_spent", "refresh"));
        await Assert.That(stopped.GetProperty("message").GetString()).Contains("Wait 7 seconds");
        await Assert.That(stopped.GetProperty("difference").GetString()).IsEqualTo("Sent 1 index and 1 folder. Left 1 document and 1 dossier.");
        await Assert.That(finished.GetProperty("outcome").GetString()).IsEqualTo("applied");
        await Assert.That(sut.Network.Writes).IsEqualTo(2);
        await Assert.That(States(await CompareAsync(sut, cancellationToken)).Distinct()).IsEquivalentTo(["same"]);
    }

    /// <summary>
    /// Somebody else signs in on this PC while a publish runs. The person who said yes is no longer the one who would
    /// send, so the publish stops there: nothing goes to the host under the second sign-in, and the receipt names what
    /// the first one sent. A new preview and a new yes send the rest.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C11")]
    public async Task Publish_WhileSomebodyElseSignsIn_SendsNothingUnderTheSecondSignIn(CancellationToken cancellationToken)
    {
        // Arrange
        var person = new PersonOnThisPc();
        await using PairedInstallation sut = await PairedInstallation.StartAsync(Accept, cancellationToken, person: person);
        await SeedAsync(sut.OnThisPc, "evidence.md", cancellationToken);
        person.SignIn = () => sut.Network.Writes < 2 ? "first" : "second";

        // Act
        JsonElement stopped = await PublishAsync(sut, Index, publishMine: false, cancellationToken);
        int sentByTheFirst = sut.Network.Writes;
        person.SignIn = () => "second";
        JsonElement finished = await PublishAsync(sut, Index, publishMine: false, cancellationToken);

        // Assert
        await Assert.That(stopped.GetProperty("outcome").GetString()).IsEqualTo("partly_applied");
        await Assert.That(stopped.GetProperty("difference").GetString()).IsEqualTo("Sent 1 index and 1 folder. Left 1 document and 1 dossier.");
        await Assert.That(sentByTheFirst).IsEqualTo(2);
        await Assert.That(finished.GetProperty("outcome").GetString()).IsEqualTo("applied");
        await Assert.That(States(await CompareAsync(sut, cancellationToken)).Distinct()).IsEquivalentTo(["same"]);
    }

    /// <summary>
    /// Somebody else signs in on this PC while the question to the person is open. The yes is the answer of the first
    /// person, so nothing is sent as the second: the plan no longer holds.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C11")]
    public async Task Publish_SomebodyElseSignsInWhileTheQuestionIsOpen_SendsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        var person = new PersonOnThisPc();
        await using PairedInstallation sut = await PairedInstallation.StartAsync(Accept, cancellationToken, person: person);
        await SeedAsync(sut.OnThisPc, "evidence.md", cancellationToken);
        person.SignIn = () => sut.Server.Asked.Count == 0 ? "first" : "second";

        // Act
        JsonElement receipt = await PublishAsync(sut, Index, publishMine: false, cancellationToken);

        // Assert
        await Assert.That(sut.Server.Asked.Count).IsEqualTo(1);
        await Assert.That(receipt.GetProperty("outcome").GetString()).IsEqualTo("rejected");
        await Assert.That(receipt.GetProperty("message").GetString()).Contains("somebody signed in again on this PC");
        await Assert.That(sut.Network.Writes).IsEqualTo(0);
    }

    /// <summary>
    /// The same for the view of a client that cannot ask: its dialog shows the question that the first call returned, and
    /// by the time of the second call somebody else is signed in. The view is told to compare again.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C11")]
    public async Task ViewPublish_SomebodyElseSignsInBeforeTheYesOfTheDialog_SendsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        var person = new PersonOnThisPc();
        await using PairedInstallation sut = await PairedInstallation.StartAsync(answer: null, cancellationToken, person: person);
        await SeedAsync(sut.OnThisPc, "evidence.md", cancellationToken);
        CallToolResult compared = await CompareAsync(sut, cancellationToken);
        string plan = compared.StructuredContent!.Value.GetProperty("plan").GetString()!;
        CallToolResult asked = await sut.Server.CallAsync("index_local_copy_publish", new { plan }, cancellationToken);
        person.SignIn = () => "second";

        // Act
        CallToolResult confirmed = await sut.Server.CallAsync("index_local_copy_publish", new { plan, confirmed = true }, cancellationToken);

        // Assert
        await Assert.That(asked.StructuredContent!.Value.GetProperty("requiresConfirmation").GetBoolean()).IsTrue();
        await Assert.That(confirmed.IsError ?? false).IsTrue();
        await Assert.That(IndexPublishingSession.MemberOf(confirmed)).IsEqualTo("plan");
        await Assert.That(sut.Network.Writes).IsEqualTo(0);
    }

    /// <summary>
    /// A caller must choose whether to check a fetch or prepare an outgoing dossier.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C11")]
    public async Task Compare_FetchWithPublishMine_RefusesTheConflictingChoice(CancellationToken cancellationToken)
    {
        // Arrange
        await using PairedInstallation sut = await PairedInstallation.StartAsync(Accept, cancellationToken);

        // Act
        CallToolResult result = await sut.Server.CallAsync("index_local_copy_compare",
            new { workspaceId = CatalogSeed.Workspace, shortKey = Key, dossierId = s_dossier, forFetch = true, publishMine = true }, cancellationToken);

        // Assert
        await Assert.That(result.IsError ?? false).IsTrue();
        await Assert.That(ConnectedIndexServer.FailureOf(result).Kind).IsEqualTo("Validation");
        await Assert.That(result.Content.OfType<TextContentBlock>().Single().Text).IsEqualTo("A fetch cannot plan a publish.");
        await Assert.That(sut.Network.Writes).IsEqualTo(0);
    }

    /// <summary>
    /// An older sign-in without an identifier can still fetch but cannot establish who will confirm a publish.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C11")]
    public async Task PublishPreview_UnnamedSignIn_AllowsFetchButRefusesAPlan(CancellationToken cancellationToken)
    {
        // Arrange
        var person = new PersonOnThisPc { SignIn = () => null };
        await using PairedInstallation sut = await PairedInstallation.StartAsync(Accept, cancellationToken, person: person);
        await SeedAsync(sut.OnTheHost, "evidence.md", cancellationToken);

        // Act
        CallToolResult fetch = await sut.Server.CallAsync("index_fetch", new { address = Index }, cancellationToken);
        CallToolResult preview = await sut.Server.CallAsync("index_publish_preview", new { address = Index }, cancellationToken);
        CallToolResult comparison = await CompareAsync(sut, cancellationToken);
        var scope = new { workspaceId = CatalogSeed.Workspace, shortKey = Key };
        CallToolResult preflight = await sut.Server.CallAsync("index_local_copy_compare",
            new { scope.workspaceId, scope.shortKey, forFetch = true }, cancellationToken);
        CallToolResult repeat = await sut.Server.CallAsync("index_local_copy_fetch", scope, cancellationToken);

        // Assert
        await Assert.That(preflight.StructuredContent!.Value.GetProperty("onThisPc").GetBoolean()).IsTrue();
        await Assert.That(preflight.StructuredContent!.Value.GetProperty("plan").ValueKind).IsEqualTo(JsonValueKind.Null);
        await Assert.That(repeat.IsError ?? false).IsFalse();
        await Assert.That(fetch.IsError ?? false).IsFalse();
        await Assert.That(ConnectedIndexServer.FailureOf(preview).Kind).IsEqualTo("Forbidden");
        await Assert.That(ConnectedIndexServer.FailureOf(comparison).Kind).IsEqualTo("Forbidden");
        await Assert.That(sut.Network.Writes).IsEqualTo(0);
    }

    /// <summary>
    /// What goes to the host along with a document is part of what the person sees: the preview, the question and the view
    /// all show its title and its description.
    /// </summary>
    [Test]
    public async Task Publish_OfADocumentWithATitleAndADescription_ShowsThemBeforeTheyAreSent(CancellationToken cancellationToken)
    {
        // Arrange
        await using PairedInstallation sut = await PairedInstallation.StartAsync(Accept, cancellationToken);
        await SeedAsync(sut.OnThisPc, "evidence.md", cancellationToken);
        await sut.OnThisPc.Documents.AdmitDocumentAsync(new(new(CatalogSeed.Workspace, Key), "0a1b2c3d", "Sources", "adr-0099.md", "Gateway timeouts",
            "Why the gateway gives up after 45 seconds.", Convert.ToBase64String(Encoding.UTF8.GetBytes("# ADR 99"))), cancellationToken);

        // Act
        JsonElement preview = await sut.AskAsync("index_publish_preview", new { address = Index }, cancellationToken);
        CallToolResult compared = await CompareAsync(sut, cancellationToken);
        await sut.AskAsync("index_publish", new { plan = preview.GetProperty("plan").GetString() }, cancellationToken);

        // Assert
        (string?, string?) expected = ("Gateway timeouts", "Why the gateway gives up after 45 seconds.");
        JsonElement sent = preview.GetProperty("wouldSend").EnumerateArray().Single(thing => thing.GetProperty("name").GetString() == "adr-0099.md");
        JsonElement listed = compared.StructuredContent!.Value.GetProperty("things").EnumerateArray()
            .Single(thing => thing.GetProperty("name").GetString() == "adr-0099.md");
        await Assert.That((sent.GetProperty("title").GetString(), sent.GetProperty("description").GetString())).IsEqualTo(expected);
        await Assert.That((listed.GetProperty("title").GetString(), listed.GetProperty("description").GetString())).IsEqualTo(expected);
        await Assert.That(sut.Server.Asked.Single()).Contains("Their titles and descriptions are sent with them.");
    }

    /// <summary>
    /// The three tools of the view answer with the payloads that the web app reads: a comparison with a plan, a
    /// publish and a fetch.
    /// </summary>
    [Test]
    public async Task ViewTools_OverBothPlaces_ReturnThePayloadsTheWebAppReads(CancellationToken cancellationToken)
    {
        // Arrange
        await using PairedInstallation sut = await PairedInstallation.StartAsync(Accept, cancellationToken);
        string document = await SeedAsync(sut.OnThisPc, "evidence.md", cancellationToken);
        object scope = new { workspaceId = CatalogSeed.Workspace, shortKey = Key };

        // Act
        CallToolResult compared = await sut.Server.CallAsync("index_local_copy_compare", scope, cancellationToken);
        string plan = compared.StructuredContent!.Value.GetProperty("plan").GetString()!;
        CallToolResult published = await sut.Server.CallAsync("index_local_copy_publish", new { plan }, cancellationToken);
        await ReviseAsync(sut.OnTheHost, s_onTheHost, "Changed on the host", cancellationToken);
        CallToolResult fetched = await sut.Server.CallAsync("index_local_copy_fetch", scope, cancellationToken);

        // Assert
        // The ID of an uploaded document is made by the storage, and the digest of a plan follows from it.
        var generated = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [document] = "evidence",
            [plan] = $"publish-v1.plain.{new string('A', 64)}@{Index}"
        };
        JsonElement Normalized(JsonElement value) => WebPayload.Normalize(value, generated);
        await WebPayload.MatchAsync("index_local_copy_compare", "seeded", compared, cancellationToken, Normalized);
        await WebPayload.MatchAsync("index_local_copy_publish", "seeded", published, cancellationToken, Normalized);
        await WebPayload.MatchAsync("index_local_copy_fetch", "seeded", fetched, cancellationToken, Normalized);
    }

    /// <summary>
    /// Fetches an index of the host, requires the same bytes on this PC, no write to the host, and the notice for
    /// third-party text on a local read of what was fetched.
    /// </summary>
    [Test]
    public async Task Fetch_OfAnIndexOfTheHost_MakesACopyWhoseTextCarriesTheThirdPartyNotice(CancellationToken cancellationToken)
    {
        // Arrange
        await using PairedInstallation sut = await PairedInstallation.StartAsync(answer: null, cancellationToken);
        string document = await SeedAsync(sut.OnTheHost, "evidence.md", cancellationToken);

        // Act
        JsonElement receipt = await sut.AskAsync("index_fetch", new { address = Index }, cancellationToken);
        JsonElement repeat = await sut.AskAsync("index_fetch", new { address = Index }, cancellationToken);
        CallToolResult read = await sut.Server.CallAsync("index_document_read",
            new { workspaceId = CatalogSeed.Workspace, shortKey = Key, documentId = document, storage = "local" }, cancellationToken);
        CallToolResult source = await sut.Server.CallAsync("index_dossier_source_read", new
        {
            workspaceId = CatalogSeed.Workspace,
            shortKey = Key,
            dossierId = s_dossier,
            revisionId = s_first,
            documentId = document,
            storage = "local"
        }, cancellationToken);

        // Assert
        await Assert.That(receipt.GetProperty("outcome").GetString()).IsEqualTo("applied");
        await Assert.That(repeat.GetProperty("outcome").GetString()).IsEqualTo("already_applied");
        await Assert.That(sut.Network.Writes).IsEqualTo(0);
        await Assert.That(await sut.OnThisPc.Documents.ReadOriginalAsync(CatalogSeed.Workspace, Key, document, cancellationToken))
            .IsEquivalentTo(s_evidence);
        await Assert.That(Notice(read)).IsNotNull();
        await Assert.That(Notice(source)).IsNotNull();
    }

    /// <summary>
    /// Follows the way a person works: fetch, change the dossier here, publish, and find the new revision on the host.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C26")]
    [EpicRequirement("REQ-C28")]
    public async Task FetchChangePublish_OfOneDossier_PutsTheNewRevisionOnTheHost(CancellationToken cancellationToken)
    {
        // Arrange
        await using PairedInstallation sut = await PairedInstallation.StartAsync(Accept, cancellationToken);
        await SeedAsync(sut.OnTheHost, "evidence.md", cancellationToken);
        await sut.AskAsync("index_fetch", new { address = Dossier }, cancellationToken);
        await ReviseAsync(sut.OnThisPc, s_onThisPc, "Changed on this PC", cancellationToken);

        // Act
        JsonElement receipt = await PublishAsync(sut, Dossier, publishMine: false, cancellationToken);

        // Assert
        await Assert.That(receipt.GetProperty("outcome").GetString()).IsEqualTo("applied");
        DossierRead published = await sut.OnTheHost.Dossiers.ReadDossierAsync(CatalogSeed.Workspace, Key, s_dossier, null, cancellationToken);
        await Assert.That(published.Dossier.RevisionId).IsEqualTo(s_onThisPc);
        await Assert.That(published.ExecutiveSummary).IsEqualTo("Changed on this PC");
        await Assert.That(sut.Network.Writes).IsEqualTo(1);
    }

    /// <summary>
    /// Requires that a dossier that changed in both places stays as it is in each place without a choice, and that
    /// either choice leaves both places with one newest revision.
    /// </summary>
    /// <param name="publishMine">Whether the person keeps the version of this PC and not that of the host.</param>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task DossierThatChangedInBothPlaces_IsReplacedOnlyByTheChoiceOfThePerson(bool publishMine, CancellationToken cancellationToken)
    {
        // Arrange
        await using PairedInstallation sut = await PairedInstallation.StartAsync(Accept, cancellationToken);
        await SeedAsync(sut.OnTheHost, "evidence.md", cancellationToken);
        await sut.AskAsync("index_fetch", new { address = Index }, cancellationToken);
        await ReviseAsync(sut.OnThisPc, s_onThisPc, "Mine", cancellationToken);
        await ReviseAsync(sut.OnTheHost, s_onTheHost, "Theirs", cancellationToken);

        // Act
        JsonElement fetched = await sut.AskAsync("index_fetch", new { address = Index }, cancellationToken);
        JsonElement preview = await sut.AskAsync("index_publish_preview", new { address = Index }, cancellationToken);
        string here = await SummaryAsync(sut.OnThisPc, cancellationToken);
        string there = await SummaryAsync(sut.OnTheHost, cancellationToken);
        JsonElement chosen = publishMine
            ? await PublishAsync(sut, Dossier, publishMine: true, cancellationToken)
            : await sut.AskAsync("index_fetch", new { address = Dossier, takeHost = true }, cancellationToken);

        // Assert
        await Assert.That(fetched.GetProperty("outcome").GetString()).IsEqualTo("already_applied");
        await Assert.That(preview.TryGetProperty("plan", out _)).IsFalse();
        await Assert.That(here).IsEqualTo("Mine");
        await Assert.That(there).IsEqualTo("Theirs");
        await Assert.That(chosen.GetProperty("outcome").GetString()).IsEqualTo("applied");
        string kept = publishMine ? "Mine" : "Theirs";
        await Assert.That(await SummaryAsync(sut.OnThisPc, cancellationToken)).IsEqualTo(kept);
        await Assert.That(await SummaryAsync(sut.OnTheHost, cancellationToken)).IsEqualTo(kept);
        await Assert.That(States(await CompareAsync(sut, cancellationToken)).Distinct()).IsEquivalentTo(["same"]);
    }

    /// <summary>
    /// Requires that a dossier goes to neither place when the other place holds other content of the same size under the
    /// ID of its source, and that the comparison and the preview show it before anything is carried over.
    /// </summary>
    /// <param name="publish">Whether the dossier is on this PC and would be published, and not on the host to be fetched.</param>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task DossierWhoseSourceHasOtherContentInTheOtherPlace_IsCarriedInNeitherDirection(bool publish, CancellationToken cancellationToken)
    {
        // Arrange
        await using PairedInstallation sut = await PairedInstallation.StartAsync(Accept, cancellationToken);
        IndexTestApplication from = publish ? sut.OnThisPc : sut.OnTheHost;
        IndexTestApplication to = publish ? sut.OnTheHost : sut.OnThisPc;
        string document = await SeedAsync(from, "evidence.md", cancellationToken);
        await to.Catalogs.CreateIndexAsync(CatalogSeed.Workspace, Key, "Published", "An index with a copy", cancellationToken);
        await to.Catalogs.CreateFolderAsync(CatalogSeed.Workspace, Key, "Sources", cancellationToken);
        await to.Documents.AdmitDocumentAsync(new(new(CatalogSeed.Workspace, Key), document, "Sources", "evidence.md", null, null,
            Convert.ToBase64String(s_otherEvidence)), cancellationToken);

        // Act
        CallToolResult compared = await CompareAsync(sut, cancellationToken);
        JsonElement preview = await sut.AskAsync("index_publish_preview", new { address = Index }, cancellationToken);
        await sut.AskAsync("index_fetch", new { address = Index }, cancellationToken);

        // Assert
        await Assert.That(States(compared)).Contains("clash");
        await Assert.That(preview.TryGetProperty("plan", out _)).IsFalse();
        JsonElement left = preview.GetProperty("wouldLeave").EnumerateArray().First();
        await Assert.That((left.GetProperty("kind").GetString(), left.GetProperty("name").GetString())).IsEqualTo(("document", "evidence.md"));
        await Assert.That(left.GetProperty("reason").GetString()).Contains("different content");
        await Assert.That(await to.Dossiers.ListDossiersAsync(CatalogSeed.Workspace, Key, cancellationToken)).IsEmpty();
        await Assert.That(await to.Documents.ReadOriginalAsync(CatalogSeed.Workspace, Key, document, cancellationToken))
            .IsEquivalentTo(s_otherEvidence, CollectionOrdering.Matching);
        await Assert.That(sut.Network.Writes).IsEqualTo(0);
    }

    /// <summary>
    /// Requires that a plan is refused when either place changed after the preview, before anyone is asked.
    /// </summary>
    [Test]
    public async Task Publish_OfAPlanThatNoLongerFits_IsRefusedBeforeThePersonIsAsked(CancellationToken cancellationToken)
    {
        // Arrange
        await using PairedInstallation sut = await PairedInstallation.StartAsync(Accept, cancellationToken);
        await SeedAsync(sut.OnThisPc, "evidence.md", cancellationToken);
        JsonElement preview = await sut.AskAsync("index_publish_preview", new { address = Index }, cancellationToken);
        await ReviseAsync(sut.OnThisPc, s_onThisPc, "Changed after the preview", cancellationToken);

        // Act
        JsonElement receipt = await sut.AskAsync("index_publish", new { plan = preview.GetProperty("plan").GetString() }, cancellationToken);

        // Assert
        await Assert.That(receipt.GetProperty("code").GetString()).IsEqualTo("head_changed");
        await Assert.That(receipt.GetProperty("retry").GetString()).IsEqualTo("refresh");
        await Assert.That(sut.Server.Asked).IsEmpty();
        await Assert.That(sut.Network.Writes).IsEqualTo(0);
    }

    /// <summary>
    /// Requires that a summary that was saved after the preview does not go to the host under that plan: the plan is
    /// refused, and a new plan sends the new title and description.
    /// </summary>
    [Test]
    public async Task Publish_OfAPlanFromBeforeASummary_IsRefusedAndANewPlanSendsTheSummary(CancellationToken cancellationToken)
    {
        // Arrange
        await using PairedInstallation sut = await PairedInstallation.StartAsync(Accept, cancellationToken);
        string document = await SeedAsync(sut.OnThisPc, "evidence.md", cancellationToken);
        JsonElement preview = await sut.AskAsync("index_publish_preview", new { address = Index }, cancellationToken);
        IndexSummaryReservation reserved =
            await sut.OnThisPc.Summaries.RequestSummaryAsync(CatalogSeed.Workspace, Key, document, suggestTitle: true, cancellationToken);
        sut.OnThisPc.Summaries.SaveSummary(reserved.RequestId, ["Saved after the preview."], "Another title");

        // Act
        JsonElement refused = await sut.AskAsync("index_publish", new { plan = preview.GetProperty("plan").GetString() }, cancellationToken);
        int writesUnderTheOldPlan = sut.Network.Writes;
        int askedUnderTheOldPlan = sut.Server.Asked.Count;
        JsonElement sent = await PublishAsync(sut, Index, publishMine: false, cancellationToken);

        // Assert
        await Assert.That((refused.GetProperty("code").GetString(), writesUnderTheOldPlan, askedUnderTheOldPlan)).IsEqualTo(("head_changed", 0, 0));
        await Assert.That(sent.GetProperty("outcome").GetString()).IsEqualTo("applied");
        IndexSources onHost = await sut.OnTheHost.Catalogs.SourcesAsync(CatalogSeed.Workspace, Key, cancellationToken);
        IndexDocument published = onHost.Documents.Single();
        await Assert.That((published.Title, published.Description)).IsEqualTo(("Another title", "Saved after the preview."));
    }

    // An index with one folder, one document under an ID of this place and one dossier that names it as its source.
    private static async Task<string> SeedAsync(IndexTestApplication place, string fileName, CancellationToken cancellationToken)
    {
        await place.Catalogs.CreateIndexAsync(CatalogSeed.Workspace, Key, "Published", "An index with a copy", cancellationToken);
        IndexFolder folder = await place.Catalogs.CreateFolderAsync(CatalogSeed.Workspace, Key, "Sources", cancellationToken);
        UploadResult uploaded = await place.Documents.UploadAsync(new(Guid.NewGuid(), new(CatalogSeed.Workspace, Key), folder.Id, fileName,
            Convert.ToBase64String(s_evidence), Path.GetFileNameWithoutExtension(fileName), "What was measured"), cancellationToken);
        string document = uploaded.Receipt.DocumentId;
        // The second place of a comparison gets a dossier of its own, since a dossier ID names one dossier.
        Guid dossier = fileName == "pc.md" ? Guid.NewGuid() : s_dossier;
        await place.Dossiers.SaveDossierAsync(CatalogSeed.Workspace, Key, new DossierDraft(dossier, s_first, null, "Measurements", "", "As measured",
            new DossierPageDraft(s_page, "Main", "# Measurements\n\nSee the source."), [], [document]), cancellationToken);
        return document;
    }

    // A document in the same folder that no dossier names, larger as base64 than the host of the test takes in one request.
    private static async Task AddLargeDocumentAsync(IndexTestApplication place, CancellationToken cancellationToken)
    {
        IndexSources sources = await place.Catalogs.SourcesAsync(CatalogSeed.Workspace, Key, cancellationToken);
        await place.Documents.UploadAsync(new(Guid.NewGuid(), new(CatalogSeed.Workspace, Key), sources.Folders.Single().Id, "large.md",
            Convert.ToBase64String(Encoding.UTF8.GetBytes("# Large\n\n" + new string('x', 8192))), "Large", "More than one request holds"), cancellationToken);
    }

    private static async Task ReviseAsync(IndexTestApplication place, Guid revision, string summary, CancellationToken cancellationToken)
    {
        DossierDraft draft = await place.Dossiers.EditDossierAsync(CatalogSeed.Workspace, Key, s_dossier, cancellationToken);
        await place.Dossiers.SaveDossierAsync(CatalogSeed.Workspace, Key, draft with { RevisionId = revision, ExecutiveSummary = summary }, cancellationToken);
    }

    private static async Task<string> SummaryAsync(IndexTestApplication place, CancellationToken cancellationToken) =>
        (await place.Dossiers.ReadDossierAsync(CatalogSeed.Workspace, Key, s_dossier, null, cancellationToken)).ExecutiveSummary;

    private static Task<CallToolResult> CompareAsync(PairedInstallation installation, CancellationToken cancellationToken) =>
        installation.Server.CallAsync("index_local_copy_compare", new { workspaceId = CatalogSeed.Workspace, shortKey = Key }, cancellationToken);

    private static async Task<JsonElement> PublishAsync(PairedInstallation installation, string address, bool publishMine, CancellationToken cancellationToken)
    {
        JsonElement preview = await installation.AskAsync("index_publish_preview", new { address, publishMine }, cancellationToken);
        return await installation.AskAsync("index_publish", new { plan = preview.GetProperty("plan").GetString() }, cancellationToken);
    }

    private static IReadOnlyList<string> States(CallToolResult compared) =>
        [.. compared.StructuredContent!.Value.GetProperty("things").EnumerateArray().Select(thing => thing.GetProperty("state").GetString()!)];

    private static string? Notice(CallToolResult read) =>
        read.StructuredContent!.Value.TryGetProperty("dataNotice", out JsonElement notice) ? notice.GetString() : null;
}
