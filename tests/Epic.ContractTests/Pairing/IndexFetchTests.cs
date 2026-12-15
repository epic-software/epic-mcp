using Epic.Index;
using Epic.Index.Domain;
using Epic.Index.Pairing;
using Epic.Testing;

namespace Epic.ContractTests.Pairing;

/// <summary>
/// Verifies a fetch: it makes the local copy, brings folders, documents and the newest revisions of dossiers from the
/// host, leaves what clashes or changed in both places, and never writes to the host.
/// </summary>
/// <remarks>
/// Each test stores its case in two places in memory and fetches through the pairing. The host counts the writes it
/// is asked for, so a test can show that there were none.
/// </remarks>
[Property("Boundary", "Contract")]
public sealed class IndexFetchTests
{
    private const string Reports = "Reports";
    private const string First = "aaaaaaa1";
    private const string Second = "bbbbbbb2";
    private static readonly IndexDestination s_index = PairedPlaces.Index;
    private static readonly Guid s_dossier = new("0d5b1c7e-52f1-4d0a-9d3b-6f1a2b3c4d5e");
    private static readonly Guid s_one = new("11111111-1111-4111-8111-111111111111");
    private static readonly Guid s_two = new("22222222-2222-4222-8222-222222222222");
    private static readonly Guid s_three = new("33333333-3333-4333-8333-333333333333");
    private static readonly Guid s_other = new("7c2e9a4b-1d3f-4e5a-b6c7-d8e9f0a1b2c3");
    private static readonly Guid s_otherRevision = new("44444444-4444-4444-8444-444444444444");

    /// <summary>
    /// A fetch of an index that this PC does not hold makes the local index with the title and the description of the
    /// host.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Fetch_WhenThisPcHasNoCopy_MakesTheIndexAsTheHostHasIt(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces(onThisPc: false, onTheHost: false);
        places.Host.HasIndex(s_index, "Designs of the host", "Kept on the host.");

        // Act
        IndexTransfer transfer = await places.Pairing.FetchAsync(s_index, null, false, cancellationToken);

        // Assert
        IndexCatalog local = await places.ThisPc.CatalogAsync(cancellationToken);
        await Assert.That(local.Indexes).IsEquivalentTo([new IndexEntry(PairedPlaces.Workspace, "designs", "Designs of the host", "Kept on the host.")]);
        await Assert.That(transfer.Steps).IsEquivalentTo([new TransferStep(PairedKind.Index, "designs", "Designs of the host", TransferFate.Done)]);
        await Assert.That(transfer.Stopped).IsNull();
    }

    /// <summary>
    /// A fetch brings the folders, the documents and the dossiers that are only on the host, in that order: a document
    /// under the ID and with the bytes it has on the host, and a dossier as the revision it has there.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Fetch_WhatIsOnlyOnTheHost_BringsFoldersDocumentsAndDossiers(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        byte[] original = [0xEF, 0xBB, 0xBF, .. PairedPlaces.Bytes("# ADR 42\r\n")];
        places.Host.HasFolder(s_index, "Empty");
        places.Host.HasDocument(s_index, First, Reports, "adr-0042.md", original, "ADR 42", "Why the gateway times out.");
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "Hosted MCP", First));

        // Act
        IndexTransfer transfer = await places.Pairing.FetchAsync(s_index, null, false, cancellationToken);

        // Assert
        IndexSources local = await places.ThisPc.SourcesAsync(PairedPlaces.Workspace, "designs", cancellationToken);
        await Assert.That(local.Folders.Select(folder => folder.Name)).IsEquivalentTo(["Empty", Reports], CollectionOrdering.Matching);
        IndexDocument document = local.Documents.Single();
        await Assert.That((document.Id, document.OriginalFileName, document.Title, document.Description, document.Size))
            .IsEqualTo((First, "adr-0042.md", "ADR 42", "Why the gateway times out.", (long)original.Length));
        await Assert.That(await places.ThisPc.ReadOriginalAsync(PairedPlaces.Workspace, "designs", First, cancellationToken)).IsEquivalentTo(original, CollectionOrdering.Matching);
        await Assert.That(places.ThisPc.RevisionsOf(s_index, s_dossier)).IsEquivalentTo([s_one]);
        await Assert.That(transfer.Steps).IsEquivalentTo(
        [
            new TransferStep(PairedKind.Folder, "Empty", "Empty", TransferFate.Done),
            new TransferStep(PairedKind.Folder, Reports, Reports, TransferFate.Done),
            new TransferStep(PairedKind.Document, First, "adr-0042.md", TransferFate.Done) { Folder = Reports },
            new TransferStep(PairedKind.Dossier, s_dossier.ToString("D"), "Hosted MCP", TransferFate.Done, null, null, s_one)
        ], CollectionOrdering.Matching);
    }

    /// <summary>
    /// A document that was uploaded without a title is brought with the title that follows from its filename, also when
    /// that is longer than a title that is given may be.
    /// </summary>
    /// <param name="length">The length of the filename without its ending.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [Arguments(200)]
    [Arguments(201)]
    [Arguments(252)]
    public async Task Fetch_ADocumentWithALongFileNameAndNoTitle_BringsIt(int length, CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        string stem = new('a', length);
        places.Host.HasDocument(s_index, First, Reports, stem + ".md", PairedPlaces.Bytes("# ADR 42"));

        // Act
        IndexTransfer transfer = await places.Pairing.FetchAsync(s_index, null, false, cancellationToken);

        // Assert
        await Assert.That(transfer.Steps.Select(step => step.Fate)).IsEquivalentTo([TransferFate.Done, TransferFate.Done]);
        IndexSources local = await places.ThisPc.SourcesAsync(PairedPlaces.Workspace, "designs", cancellationToken);
        await Assert.That(local.Documents.Single().Title).IsEqualTo(stem);
    }

    /// <summary>
    /// A dossier where the host is ahead gets the newest revision of the host as the next local revision, and the
    /// revisions between are not brought.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Fetch_ADossierWhereTheHostIsAhead_SavesItsNewestRevisionAfterTheLocalOne(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.BothHaveRevision(PairedPlaces.Draft(s_dossier, s_one, null));
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_two, s_one));
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_three, s_two));

        // Act
        IndexTransfer transfer = await places.Pairing.FetchAsync(s_index, null, false, cancellationToken);

        // Assert
        await Assert.That(places.ThisPc.RevisionsOf(s_index, s_dossier)).IsEquivalentTo([s_one, s_three], CollectionOrdering.Matching);
        await Assert.That(transfer.Steps).IsEquivalentTo(
            [new TransferStep(PairedKind.Dossier, s_dossier.ToString("D"), "Hosted MCP", TransferFate.Done, null, s_one, s_three)]);
    }

    /// <summary>
    /// A dossier that changed in both places is left by a fetch without the choice, with the reason, and this PC keeps
    /// its own newest revision.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Fetch_ADossierThatChangedInBothPlaces_IsLeftWithTheReason(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = ChangedInBoth();

        // Act
        IndexTransfer transfer = await places.Pairing.FetchAsync(s_index, s_dossier, false, cancellationToken);

        // Assert
        await Assert.That(places.ThisPc.RevisionsOf(s_index, s_dossier)).IsEquivalentTo([s_one, s_two], CollectionOrdering.Matching);
        await Assert.That(transfer.Steps).IsEquivalentTo([new TransferStep(PairedKind.Dossier, s_dossier.ToString("D"), "Hosted MCP",
            TransferFate.Left, PairingTexts.ChangedInBoth, s_two)]);
        await Assert.That((transfer.StoredSomething, places.ThisPc.Writes)).IsEqualTo((false, 0));
    }

    /// <summary>
    /// With the choice for the version of the host, a fetch saves that version as the next local revision, and the
    /// earlier local revision stays readable.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Fetch_WithTakeHost_SavesTheVersionOfTheHostAndKeepsTheLocalRevisionReadable(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = ChangedInBoth();

        // Act
        IndexTransfer transfer = await places.Pairing.FetchAsync(s_index, s_dossier, true, cancellationToken);

        // Assert
        await Assert.That(places.ThisPc.RevisionsOf(s_index, s_dossier)).IsEquivalentTo([s_one, s_two, s_three], CollectionOrdering.Matching);
        DossierRead newest = await places.ThisPc.ReadDossierAsync(PairedPlaces.Workspace, "designs", s_dossier, null, cancellationToken);
        DossierRead earlier = await places.ThisPc.ReadDossierAsync(PairedPlaces.Workspace, "designs", s_dossier, s_two, cancellationToken);
        await Assert.That((newest.MainPage.Markdown, earlier.MainPage.Markdown))
            .IsEqualTo(($"Written as revision {s_three:D}.", $"Written as revision {s_two:D}."));
        await Assert.That(transfer.Steps).IsEquivalentTo(
            [new TransferStep(PairedKind.Dossier, s_dossier.ToString("D"), "Hosted MCP", TransferFate.Done, null, s_two, s_three)]);
        IndexComparison after = await places.Pairing.CompareAsync(s_index, s_dossier, cancellationToken);
        await Assert.That(PairedPlaces.Thing(after, PairedKind.Dossier, "Hosted MCP").State).IsEqualTo(PairedState.Same);
    }

    /// <summary>
    /// The choice for the version of the host is a choice for one dossier: a fetch of a whole index with it is refused
    /// before anything is read.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Fetch_WithTakeHostAndNoDossier_IsRefused(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = ChangedInBoth();

        // Act
        Func<Task> act = () => places.Pairing.FetchAsync(s_index, null, true, cancellationToken);

        // Assert
        IndexRuleException error = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That((error.Message, error.Member)).IsEqualTo((PairingTexts.TakeHostNeedsADossier, (string?)"takeHost"));
        await Assert.That(places.ThisPc.Writes).IsEqualTo(0);
    }

    /// <summary>
    /// A fetch is refused when this PC has no workspace with the ID of the workspace on the host, and it says to join
    /// that workspace first.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Fetch_WhenThisPcHasNoSuchWorkspace_IsRefusedAndStoresNothing(CancellationToken cancellationToken)
    {
        // Arrange
        var thisPc = new InMemoryPlace();
        var host = new InMemoryPlace();
        host.HasWorkspace(PairedPlaces.Workspace);
        host.HasIndex(s_index);
        var sut = new IndexPairing(thisPc, host);

        // Act
        Func<Task> act = () => sut.FetchAsync(s_index, null, false, cancellationToken);

        // Assert
        IndexRuleException error = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That(error.Message).IsEqualTo(
            "This PC has no workspace with the ID 5f1c2c1e-8b0a-4f43-9f55-0f6b9d2f7a10. Join the workspace of the host on this PC first, then fetch again.");
        await Assert.That((thisPc.Writes, host.Writes)).IsEqualTo((0, 0));
    }

    /// <summary>
    /// A fetch from a host that does not offer a read the fetch needs is refused, and this PC does not get an empty copy.
    /// </summary>
    /// <param name="missing">The operation that the host does not offer.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [Arguments(IndexContractOperations.ReadDocumentOriginal)]
    [Arguments(IndexContractOperations.ReadDossier)]
    [Arguments(IndexContractOperations.ReadDossierDraft)]
    public async Task Fetch_FromAHostThatDoesNotOfferWhatItNeeds_IsRefusedAndStoresNothing(string missing, CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces(onThisPc: false);
        places.Host.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "Hosted MCP", First));
        places.Host.Offered = [.. IndexContractOperations.All.Where(operation => operation != missing)];

        // Act
        Func<Task> act = () => places.Pairing.FetchAsync(s_index, null, false, cancellationToken);

        // Assert
        IndexRuleException error = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That((error.Message, places.ThisPc.Writes)).IsEqualTo((InMemoryPlace.NotOffered, 0));
    }

    /// <summary>
    /// A fetch of an index that the host does not hold is not found.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Fetch_WhenTheHostDoesNotHoldTheIndex_IsNotFound(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces(onTheHost: false);

        // Act
        Func<Task> act = () => places.Pairing.FetchAsync(s_index, null, false, cancellationToken);

        // Assert
        IndexNotFoundException error = (await Assert.That(act).ThrowsExactly<IndexNotFoundException>())!;
        await Assert.That(error.Message).IsEqualTo(PairingTexts.NoIndexOnTheHost);
    }

    /// <summary>
    /// A fetch of one dossier that the host does not hold is not found, also when this PC holds it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Fetch_OneDossierThatTheHostDoesNotHold_IsNotFound(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null));

        // Act
        Func<Task> act = () => places.Pairing.FetchAsync(s_index, s_dossier, false, cancellationToken);

        // Assert
        IndexNotFoundException error = (await Assert.That(act).ThrowsExactly<IndexNotFoundException>())!;
        await Assert.That(error.Message).IsEqualTo(PairingTexts.NoDossierOnTheHost);
    }

    /// <summary>
    /// A second fetch finds nothing to bring: it reports no step and asks this PC for no write.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Fetch_ASecondTime_BringsNothing(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces(onThisPc: false);
        places.Host.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "Hosted MCP", First));
        await places.Pairing.FetchAsync(s_index, null, false, cancellationToken);
        int writesOfTheFirst = places.ThisPc.Writes;

        // Act
        IndexTransfer second = await places.Pairing.FetchAsync(s_index, null, false, cancellationToken);

        // Assert
        await Assert.That(second.Steps).IsEmpty();
        await Assert.That((writesOfTheFirst, places.ThisPc.Writes)).IsEqualTo((4, 4));
    }

    /// <summary>
    /// A fetch never writes to the host, whatever it brings and also with the choice for the version of the host.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C26")]
    public async Task Fetch_OfEveryKindOfThing_NeverWritesToTheHost(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = ChangedInBoth();
        places.Host.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_other, s_otherRevision, null, "Only on the host", First));
        places.ThisPc.HasDocument(s_index, Second, "Local only", "mine.md", PairedPlaces.Bytes("# Mine"));

        // Act
        IndexTransfer whole = await places.Pairing.FetchAsync(s_index, null, false, cancellationToken);
        IndexTransfer one = await places.Pairing.FetchAsync(s_index, s_dossier, true, cancellationToken);

        // Assert
        await Assert.That((whole.StoredSomething, one.StoredSomething)).IsEqualTo((true, true));
        await Assert.That(places.Host.Writes).IsEqualTo(0);
    }

    /// <summary>
    /// A document whose folder and filename another document has on this PC is left with its note, and so is the
    /// dossier that names it as a source, while the rest is brought.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Fetch_ADocumentThatClashes_IsLeftWithTheDossierThatNamesItWhileTheRestIsBrought(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.ThisPc.HasDocument(s_index, Second, Reports, "adr-0042.md", PairedPlaces.Bytes("# My ADR 42"));
        places.Host.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        places.Host.HasDocument(s_index, "ccccccc3", Reports, "adr-0043.md", PairedPlaces.Bytes("# ADR 43"));
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "Hosted MCP", First));
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_other, s_otherRevision, null, "Other dossier", "ccccccc3"));

        // Act
        IndexTransfer transfer = await places.Pairing.FetchAsync(s_index, null, false, cancellationToken);

        // Assert
        await Assert.That(transfer.Steps).IsEquivalentTo(
        [
            new TransferStep(PairedKind.Document, "ccccccc3", "adr-0043.md", TransferFate.Done) { Folder = Reports },
            new TransferStep(PairedKind.Dossier, s_dossier.ToString("D"), "Hosted MCP", TransferFate.Left,
                "It names a source that was left: adr-0042.md."),
            new TransferStep(PairedKind.Dossier, s_other.ToString("D"), "Other dossier", TransferFate.Done, null, null, s_otherRevision),
            new TransferStep(PairedKind.Document, First, "adr-0042.md", TransferFate.Left,
                "This PC has another document named adr-0042.md in folder Reports, under the ID bbbbbbb2.") { Folder = Reports }
        ], CollectionOrdering.Matching);
        await Assert.That(places.ThisPc.RevisionsOf(s_index, s_dossier)).IsEmpty();
    }

    /// <summary>
    /// A dossier is not brought to other content: when this PC holds another document of the same size under the ID of
    /// a source, the document clashes and the dossier is left, also with the choice for the version of the host.
    /// </summary>
    /// <param name="changedInBoth">Whether this PC has a version of the dossier of its own, which the choice replaces.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C26")]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Fetch_ADossierWhoseSourceHasOtherContentHere_IsLeftWithTheClash(bool changedInBoth, CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.ThisPc.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 24"));
        places.Host.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "Hosted MCP", First));
        if (changedInBoth)
        {
            places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_two, null, "Hosted MCP"));
        }

        // Act
        IndexTransfer transfer = await places.Pairing.FetchAsync(s_index, s_dossier, changedInBoth, cancellationToken);

        // Assert
        Guid? local = changedInBoth ? s_two : null;
        await Assert.That(transfer.Steps).IsEquivalentTo(
        [
            new TransferStep(PairedKind.Dossier, s_dossier.ToString("D"), "Hosted MCP", TransferFate.Left,
                "It names a source that was left: adr-0042.md.", local),
            new TransferStep(PairedKind.Document, First, "adr-0042.md", TransferFate.Left, PairingTexts.TwoContents(8)) { Folder = Reports }
        ], CollectionOrdering.Matching);
        await Assert.That((transfer.StoredSomething, places.ThisPc.Writes)).IsEqualTo((false, 0));
    }

    /// <summary>
    /// A same-size replacement must not occupy the source ID before the first local revision is saved.
    /// </summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [EpicRequirement("REQ-C26")]
    public async Task Fetch_OriginalDiffersFromThePinnedSource_LeavesBothUntilRetry(bool scoped, CancellationToken cancellationToken)
    {
        var places = new PairedPlaces();
        places.Host.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "Hosted MCP", First));
        places.Host.ServesOriginalAs(First, PairedPlaces.Bytes("# ADR 24"));
        Guid? scope = scoped ? s_dossier : null;

        IndexTransfer first = await places.Pairing.FetchAsync(s_index, scope, false, cancellationToken);

        await Assert.That(first.FellShort).IsTrue();
        await Assert.That(places.Host.DossierReads).IsEqualTo(1);
        await Assert.That(places.Host.OriginalReads).IsEqualTo(1);
        await Assert.That(places.ThisPc.RevisionsOf(s_index, s_dossier)).IsEmpty();
        IndexSources local = await places.ThisPc.SourcesAsync(PairedPlaces.Workspace, "designs", cancellationToken);
        await Assert.That(local.Documents).IsEmpty();
        places.Host.ServesOriginalAs(First, null);
        IndexTransfer retry = await places.Pairing.FetchAsync(s_index, scope, false, cancellationToken);
        await Assert.That(retry.FellShort).IsFalse();
        await Assert.That(places.ThisPc.RevisionsOf(s_index, s_dossier)).IsEquivalentTo(new[] { s_one });
    }

    /// <summary>
    /// A source must survive a retry even when the dossier itself cannot be fetched without a choice.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C26")]
    public async Task Fetch_UnresolvedDossier_StillChecksItsPinnedOriginal(CancellationToken cancellationToken)
    {
        var places = new PairedPlaces();
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_two, null));
        places.Host.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("AB"));
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_three, null, "Hosted MCP", First));
        places.Host.ServesOriginalAs(First, PairedPlaces.Bytes("BA"));
        places.Host.Offered = [.. IndexContractOperations.All.Where(operation => operation != IndexContractOperations.ReadDossierDraft)];

        IndexTransfer first = await places.Pairing.FetchAsync(s_index, null, false, cancellationToken);

        await Assert.That(PairedPlaces.Step(first.Steps, PairedKind.Document, "adr-0042.md").Reason).IsEqualTo(PairingTexts.DifferentSource);
        await Assert.That(PairedPlaces.Step(first.Steps, PairedKind.Dossier, "Hosted MCP").Reason).IsEqualTo(PairingTexts.ChangedInBoth);
        IndexSources local = await places.ThisPc.SourcesAsync(PairedPlaces.Workspace, "designs", cancellationToken);
        await Assert.That(local.Documents).IsEmpty();

        places.Host.ServesOriginalAs(First, null);
        await places.Pairing.FetchAsync(s_index, null, false, cancellationToken);
        byte[] admitted = await places.ThisPc.ReadOriginalAsync(PairedPlaces.Workspace, "designs", First, cancellationToken);
        await Assert.That(admitted).IsEquivalentTo(PairedPlaces.Bytes("AB"), CollectionOrdering.Matching);
        await Assert.That(places.ThisPc.RevisionsOf(s_index, s_dossier)).IsEquivalentTo([s_two]);
    }

    /// <summary>
    /// The document can be here from an earlier run that went wrong. A dossier that appears on the host later is still
    /// not brought to it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Fetch_ADossierWhoseSourceCameWrongInAnEarlierFetch_IsLeftWithTheClash(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.Host.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        places.Host.ServesOriginalAs(First, PairedPlaces.Bytes("# ADR 24"));
        IndexTransfer earlier = await places.Pairing.FetchAsync(s_index, null, false, cancellationToken);
        places.Host.ServesOriginalAs(First, null);
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "Hosted MCP", First));

        // Act
        IndexTransfer transfer = await places.Pairing.FetchAsync(s_index, null, false, cancellationToken);

        // Assert
        await Assert.That(earlier.StoredSomething).IsTrue();
        await Assert.That(transfer.Steps.Select(step => (step.Name, step.Fate))).IsEquivalentTo(new[]
        {
            ("Hosted MCP", TransferFate.Left),
            ("adr-0042.md", TransferFate.Left)
        }, CollectionOrdering.Matching);
        await Assert.That(places.ThisPc.RevisionsOf(s_index, s_dossier)).IsEmpty();
    }

    /// <summary>
    /// An original that comes with another size than the host lists is not stored, and the dossier that names it is
    /// left. A fetch after that brings both, because this PC kept nothing under the ID.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Fetch_ADocumentThatDoesNotArriveWhole_IsLeftAndComesWithTheNextFetch(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.Host.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "Hosted MCP", First));
        places.Host.ServesOriginalAs(First, PairedPlaces.Bytes("# ADR"));

        // Act
        IndexTransfer first = await places.Pairing.FetchAsync(s_index, null, false, cancellationToken);
        places.Host.ServesOriginalAs(First, null);
        IndexTransfer second = await places.Pairing.FetchAsync(s_index, null, false, cancellationToken);

        // Assert
        await Assert.That(first.Steps.Select(step => (step.Name, step.Fate, step.Reason))).IsEquivalentTo(new[]
        {
            (Reports, TransferFate.Done, (string?)null),
            ("adr-0042.md", TransferFate.Left,
                (string?)"The host lists 8 bytes for it and sent 5, so it did not arrive whole and was not stored: fetch it again."),
            ("Hosted MCP", TransferFate.Left, (string?)"It names a source that was left: adr-0042.md.")
        }, CollectionOrdering.Matching);
        await Assert.That(first.FellShort).IsTrue();
        await Assert.That(second.Steps.Select(step => (step.Name, step.Fate))).IsEquivalentTo(new[]
        {
            ("adr-0042.md", TransferFate.Done),
            ("Hosted MCP", TransferFate.Done)
        }, CollectionOrdering.Matching);
        await Assert.That(await places.ThisPc.ReadOriginalAsync(PairedPlaces.Workspace, "designs", First, cancellationToken))
            .IsEquivalentTo(PairedPlaces.Bytes("# ADR 42"), CollectionOrdering.Matching);
    }

    /// <summary>
    /// A dossier that got a new revision on the host after the comparison is left: nobody compared the sources that the
    /// new revision names.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Fetch_ADossierThatChangedOnTheHostSinceTheComparison_IsLeft(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.ThisPc.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 24"));
        places.Host.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null));
        places.Host.BeforeDraftRead = () => places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_two, s_one, "Hosted MCP", First));

        // Act
        IndexTransfer transfer = await places.Pairing.FetchAsync(s_index, null, false, cancellationToken);

        // Assert
        await Assert.That(transfer.Steps).IsEquivalentTo([new TransferStep(PairedKind.Dossier, s_dossier.ToString("D"), "Hosted MCP",
            TransferFate.Left, "It changed on the host since the comparison, so fetch it again.")]);
        await Assert.That((transfer.FellShort, places.ThisPc.Writes)).IsEqualTo((true, 0));
    }

    /// <summary>
    /// A fetch of one dossier brings that dossier with the sources it names and their folders, and nothing else of the
    /// index.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Fetch_OneDossier_BringsThatDossierWithItsSourcesAndNothingElse(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces(onThisPc: false);
        places.Host.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        places.Host.HasDocument(s_index, Second, "Other", "other.md", PairedPlaces.Bytes("# Other"));
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "Hosted MCP", First));
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_other, s_otherRevision, null, "Other dossier", Second));

        // Act
        IndexTransfer transfer = await places.Pairing.FetchAsync(s_index, s_dossier, false, cancellationToken);

        // Assert
        await Assert.That(transfer.DossierId).IsEqualTo(s_dossier);
        await Assert.That(transfer.Steps.Select(step => (step.Kind, step.Name, step.Fate))).IsEquivalentTo(new[]
        {
            (PairedKind.Index, "Technical designs", TransferFate.Done),
            (PairedKind.Folder, Reports, TransferFate.Done),
            (PairedKind.Document, "adr-0042.md", TransferFate.Done),
            (PairedKind.Dossier, "Hosted MCP", TransferFate.Done)
        }, CollectionOrdering.Matching);
        IndexSources local = await places.ThisPc.SourcesAsync(PairedPlaces.Workspace, "designs", cancellationToken);
        await Assert.That((local.Folders.Count, local.Documents.Count, places.ThisPc.RevisionsOf(s_index, s_other).Count)).IsEqualTo((1, 1, 0));
    }

    /// <summary>
    /// A fetch that the local storage stops halfway keeps what it stored, reports the rest as left and names what
    /// stopped it. A fetch that is run again brings the rest and stores nothing twice.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Fetch_ThatTheLocalStorageStopsHalfway_ReportsWhatWasBroughtAndIsRunAgain(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.Host.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "Hosted MCP", First));
        places.ThisPc.ThrottleWrite(2);

        // Act
        IndexTransfer stopped = await places.Pairing.FetchAsync(s_index, null, false, cancellationToken);
        IndexTransfer again = await places.Pairing.FetchAsync(s_index, null, false, cancellationToken);

        // Assert
        await Assert.That(stopped.Stopped).IsTypeOf<IndexThrottledException>();
        await Assert.That(stopped.Steps).IsEquivalentTo(
        [
            new TransferStep(PairedKind.Folder, Reports, Reports, TransferFate.Done),
            new TransferStep(PairedKind.Document, First, "adr-0042.md", TransferFate.Left, PairingTexts.StepFailed) { Folder = Reports },
            new TransferStep(PairedKind.Dossier, s_dossier.ToString("D"), "Hosted MCP", TransferFate.Left, PairingTexts.RunStopped)
        ], CollectionOrdering.Matching);
        await Assert.That(again.Stopped).IsNull();
        await Assert.That(again.Steps.Select(step => (step.Kind, step.Fate))).IsEquivalentTo(new[]
        {
            (PairedKind.Document, TransferFate.Done),
            (PairedKind.Dossier, TransferFate.Done)
        }, CollectionOrdering.Matching);
        IndexSources local = await places.ThisPc.SourcesAsync(PairedPlaces.Workspace, "designs", cancellationToken);
        await Assert.That((local.Folders.Count, local.Documents.Count)).IsEqualTo((1, 1));
    }

    /// <summary>
    /// When the local storage does not know whether it stored a document, the document is reported as unconfirmed and
    /// what follows as left. The next fetch finds what is there.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Fetch_WhoseLocalWriteIsNotConfirmed_ReportsItAsUnconfirmed(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.Host.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "Hosted MCP", First));
        places.ThisPc.LoseAnswerOfWrite(2);

        // Act
        IndexTransfer stopped = await places.Pairing.FetchAsync(s_index, null, false, cancellationToken);
        IndexTransfer again = await places.Pairing.FetchAsync(s_index, null, false, cancellationToken);

        // Assert
        await Assert.That(stopped.Steps.Select(step => (step.Name, step.Fate, step.Reason))).IsEquivalentTo(new[]
        {
            (Reports, TransferFate.Done, (string?)null),
            ("adr-0042.md", TransferFate.Unconfirmed, (string?)PairingTexts.AnswerLost),
            ("Hosted MCP", TransferFate.Left, (string?)PairingTexts.RunStopped)
        }, CollectionOrdering.Matching);
        await Assert.That(stopped.Stopped).IsTypeOf<IndexCommitUnknownException>();
        await Assert.That(again.Steps.Select(step => (step.Name, step.Fate))).IsEquivalentTo(new[] { ("Hosted MCP", TransferFate.Done) });
    }

    /// <summary>
    /// A fetch that is cancelled throws the cancellation. It is not reported as a run that stopped.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Fetch_ThatIsCancelled_Throws(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.Host.HasFolder(s_index, Reports);
        using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        await cancelled.CancelAsync();

        // Act
        Func<Task> act = () => places.Pairing.FetchAsync(s_index, null, false, cancelled.Token);

        // Assert
        await Assert.That(act).Throws<OperationCanceledException>();
        await Assert.That(places.ThisPc.Writes).IsEqualTo(0);
    }

    // One dossier with a first revision in both places, a second on this PC and a third on the host.
    private static PairedPlaces ChangedInBoth()
    {
        var places = new PairedPlaces();
        places.BothHaveRevision(PairedPlaces.Draft(s_dossier, s_one, null));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_two, s_one));
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_three, s_one));
        return places;
    }
}
