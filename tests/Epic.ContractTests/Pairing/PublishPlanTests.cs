using Epic.Index;
using Epic.Index.Domain;
using Epic.Index.Pairing;
using Epic.Modules.Index.Pairing;
using Epic.Testing;

namespace Epic.ContractTests.Pairing;

/// <summary>
/// Verifies the plan of a publish: what would be sent and in which order, what would be left and why, the digest that
/// holds a publish to the state the person saw, and that planning writes nothing.
/// </summary>
/// <remarks>
/// Each test stores its case in two places in memory and plans through the pairing.
/// </remarks>
[Property("Boundary", "Contract")]
public sealed class PublishPlanTests
{
    private const string Reports = "Reports";
    private const string First = "aaaaaaa1";
    private const string Second = "bbbbbbb2";
    private static readonly IndexDestination s_index = PairedPlaces.Index;
    private static readonly Guid s_dossier = new("0d5b1c7e-52f1-4d0a-9d3b-6f1a2b3c4d5e");
    private static readonly Guid s_one = new("11111111-1111-4111-8111-111111111111");
    private static readonly Guid s_two = new("22222222-2222-4222-8222-222222222222");
    private static readonly Guid s_three = new("33333333-3333-4333-8333-333333333333");

    /// <summary>
    /// What would be sent comes in the order the host can check: the index, the folders, the documents and then the
    /// newest revision of each dossier.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Plan_AnIndexOnlyOnThisPc_WouldSendIndexFoldersDocumentsAndDossiersInThatOrder(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces(onTheHost: false);
        places.ThisPc.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "Hosted MCP", First));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_two, s_one, "Hosted MCP", First));

        // Act
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);

        // Assert
        await Assert.That(plan.WouldSend).IsEquivalentTo(
        [
            new TransferStep(PairedKind.Index, "designs", "Technical designs", TransferFate.Done),
            new TransferStep(PairedKind.Folder, Reports, Reports, TransferFate.Done),
            new TransferStep(PairedKind.Document, First, "adr-0042.md", TransferFate.Done) { Folder = Reports },
            new TransferStep(PairedKind.Dossier, s_dossier.ToString("D"), "Hosted MCP", TransferFate.Done, null, null, s_two)
        ], CollectionOrdering.Matching);
        await Assert.That(plan.WouldLeave).IsEmpty();
    }

    /// <summary>
    /// A dossier where this PC is ahead would be sent as its newest local revision, after the newest of the host.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Plan_ADossierWhereThisPcIsAhead_WouldSendItsNewestRevisionAfterThatOfTheHost(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.BothHaveRevision(PairedPlaces.Draft(s_dossier, s_one, null));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_two, s_one));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_three, s_two));

        // Act
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);

        // Assert
        await Assert.That(plan.WouldSend).IsEquivalentTo(
            [new TransferStep(PairedKind.Dossier, s_dossier.ToString("D"), "Hosted MCP", TransferFate.Done, null, s_one, s_three)]);
    }

    /// <summary>
    /// A document that the host cannot take is left before anything is written, and so is the dossier that names it. A
    /// document of exactly the size that the host takes is sent. When the host takes more later, the plan is another one.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Plan_ADocumentLargerThanTheHostTakes_IsLeftWithTheDossierThatNamesIt(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces(onTheHost: false);
        byte[] fitting = PairedPlaces.Bytes("# Fits");
        places.ThisPc.HasDocument(s_index, First, Reports, "fits.md", fitting);
        places.ThisPc.HasDocument(s_index, Second, Reports, "large.md", PairedPlaces.Bytes("# Too large"));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "Hosted MCP", Second));
        places.Host.LargestDocument = fitting.Length;

        // Act
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        places.Host.LargestDocument = null;
        PublishPlan withRoom = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);

        // Assert
        await Assert.That(plan.WouldSend.Select(step => step.Id)).IsEquivalentTo(["designs", Reports, First]);
        await Assert.That(plan.WouldLeave.Select(step => $"{step.Id}: {step.Reason}")).IsEquivalentTo(
        [
            $"{Second}: It is larger than the host takes.",
            $"{s_dossier:D}: It names a source that was left: large.md."
        ]);
        await Assert.That(places.Host.Writes).IsEqualTo(0);
        await Assert.That(withRoom.WouldLeave).IsEmpty();
        await Assert.That(withRoom.Digest).IsNotEqualTo(plan.Digest);
    }

    /// <summary>
    /// What would be left has its reason: a document that clashes, the dossier that names it, a dossier that changed
    /// in both places and a dossier where the host is ahead. The document of the host in the clash is not among them: a
    /// publish never set out to send it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Plan_WhatWouldBeLeft_HasItsReason(CancellationToken cancellationToken)
    {
        // Arrange
        Guid naming = new("7c2e9a4b-1d3f-4e5a-b6c7-d8e9f0a1b2c3");
        Guid namingRevision = new("44444444-4444-4444-8444-444444444444");
        Guid behind = new("9e8d7c6b-5a49-4382-9716-0a1b2c3d4e5f");
        Guid behindFirst = new("55555555-5555-4555-8555-555555555555");
        Guid behindSecond = new("66666666-6666-4666-8666-666666666666");
        var places = new PairedPlaces();
        places.ThisPc.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        places.Host.HasDocument(s_index, Second, Reports, "adr-0042.md", PairedPlaces.Bytes("# Another ADR 42"));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(naming, namingRevision, null, "A names the clash", First));
        places.BothHaveRevision(PairedPlaces.Draft(s_dossier, s_one, null, "B changed in both"));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_two, s_one, "B changed in both"));
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_three, s_one, "B changed in both"));
        places.BothHaveRevision(PairedPlaces.Draft(behind, behindFirst, null, "C host ahead"));
        places.Host.HasRevision(s_index, PairedPlaces.Draft(behind, behindSecond, behindFirst, "C host ahead"));

        // Act
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);

        // Assert
        await Assert.That(plan.WouldSend).IsEmpty();
        await Assert.That(plan.WouldLeave).IsEquivalentTo(
        [
            new TransferStep(PairedKind.Document, First, "adr-0042.md", TransferFate.Left,
                "The host has another document named adr-0042.md in folder Reports, under the ID bbbbbbb2.") { Folder = Reports },
            new TransferStep(PairedKind.Dossier, naming.ToString("D"), "A names the clash", TransferFate.Left,
                "It names a source that was left: adr-0042.md."),
            new TransferStep(PairedKind.Dossier, s_dossier.ToString("D"), "B changed in both", TransferFate.Left,
                "It changed on this PC and on the host and nothing merges, so choose for this one dossier: take the version of the host, or publish yours.",
                s_three),
            new TransferStep(PairedKind.Dossier, behind.ToString("D"), "C host ahead", TransferFate.Left,
                "The host has a newer revision of it, so fetch it first.", behindSecond)
        ], CollectionOrdering.Matching);
    }

    /// <summary>
    /// A preview shows that a dossier would go to other content: the host holds another document of the same size under
    /// the ID of its source. The document and the dossier would be left, also with the choice for the local version.
    /// </summary>
    /// <param name="changedInBoth">Whether the host has a version of the dossier of its own, which the choice would follow.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Plan_ADossierWhoseSourceHasOtherContentOnTheHost_WouldLeaveBoth(bool changedInBoth, CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.ThisPc.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        places.Host.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 24"));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "Hosted MCP", First));
        if (changedInBoth)
        {
            places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_two, null, "Hosted MCP"));
        }

        // Act
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, s_dossier, changedInBoth, cancellationToken);

        // Assert
        Guid? onHost = changedInBoth ? s_two : null;
        await Assert.That(plan.WouldSend).IsEmpty();
        await Assert.That(plan.WouldLeave).IsEquivalentTo(
        [
            new TransferStep(PairedKind.Document, First, "adr-0042.md", TransferFate.Left, PairingTexts.TwoContents(8)) { Folder = Reports },
            new TransferStep(PairedKind.Dossier, s_dossier.ToString("D"), "Hosted MCP", TransferFate.Left,
                "It names a source that was left: adr-0042.md.", onHost)
        ], CollectionOrdering.Matching);
    }

    /// <summary>
    /// A thing that is only on the host is neither sent nor left by a publish, so the plan does not list it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Plan_ThingsOnlyOnTheHost_AreInNeitherList(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.Host.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "Hosted MCP", First));

        // Act
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);

        // Assert
        await Assert.That((plan.WouldSend.Count, plan.WouldLeave.Count, plan.Comparison.Things.Count)).IsEqualTo((0, 0, 4));
    }

    /// <summary>
    /// The same comparison gives the same digest, so the plan of a preview is the plan of the publish that follows it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Plan_OfTheSameComparison_GivesTheSameDigest(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = WithLocalWork();

        // Act
        PublishPlan preview = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        PublishPlan again = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);

        // Assert
        await Assert.That(again.Digest).IsEqualTo(preview.Digest);
        await Assert.That((preview.Digest.Length, preview.Digest.All(char.IsAsciiHexDigitUpper))).IsEqualTo((64, true));
    }

    /// <summary>
    /// A change on this PC after the preview gives another digest.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Plan_AfterAChangeOnThisPc_GivesAnotherDigest(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = WithLocalWork();
        PublishPlan preview = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_three, s_two, "Hosted MCP", First));

        // Act
        PublishPlan after = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);

        // Assert
        await Assert.That(after.Digest).IsNotEqualTo(preview.Digest);
    }

    /// <summary>
    /// The title and the description of a document go to the host with it, so a summary that is saved after the preview
    /// gives another digest.
    /// </summary>
    /// <param name="title">The title after the preview.</param>
    /// <param name="description">The description after the preview.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [Arguments("ADR 42", "Not for the host.")]
    [Arguments("Not for the host", "Why the gateway times out.")]
    public async Task Plan_AfterASummaryOfADocumentToSend_GivesAnotherDigest(string title, string description, CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.ThisPc.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"), "ADR 42", "Why the gateway times out.");
        PublishPlan preview = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        places.ThisPc.HasSummary(s_index, First, title, description);

        // Act
        PublishPlan after = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);

        // Assert
        await Assert.That(after.Digest).IsNotEqualTo(preview.Digest);
        await Assert.That(after.WouldSend).IsEquivalentTo(preview.WouldSend, CollectionOrdering.Matching);
    }

    /// <summary>
    /// The title and the description of an index go to the host with it, so two indexes that differ in the description
    /// alone have two digests.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Plan_OfAnIndexToSendWithAnotherDescription_HasAnotherDigest(CancellationToken cancellationToken)
    {
        // Arrange
        var one = new PairedPlaces(onThisPc: false, onTheHost: false);
        one.ThisPc.HasIndex(s_index, "Technical designs", "What was decided.");
        var other = new PairedPlaces(onThisPc: false, onTheHost: false);
        other.ThisPc.HasIndex(s_index, "Technical designs", "What was decided, and by whom.");

        // Act
        PublishPlan first = await one.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        PublishPlan second = await other.Pairing.PlanAsync(s_index, null, false, cancellationToken);

        // Assert
        await Assert.That(second.Digest).IsNotEqualTo(first.Digest);
    }

    /// <summary>
    /// A document that the host holds is not sent, so its title and its description are no part of the plan.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Plan_AfterASummaryOfADocumentThatTheHostHolds_GivesTheSameDigest(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.BothHaveDocument(First, Reports, "adr-0042.md", "# ADR 42");
        places.ThisPc.HasDocument(s_index, Second, Reports, "adr-0043.md", PairedPlaces.Bytes("# ADR 43"));
        PublishPlan preview = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        places.ThisPc.HasSummary(s_index, First, "Another title", "Another description.");

        // Act
        PublishPlan after = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);

        // Assert
        await Assert.That(after.Digest).IsEqualTo(preview.Digest);
    }

    /// <summary>
    /// A change on the host after the preview gives another digest, also when a publish would not send it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Plan_AfterAChangeOnTheHost_GivesAnotherDigest(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = WithLocalWork();
        PublishPlan preview = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        places.Host.HasFolder(s_index, "Made on the host");

        // Act
        PublishPlan after = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);

        // Assert
        await Assert.That(after.Digest).IsNotEqualTo(preview.Digest);
        await Assert.That(after.WouldSend).IsEquivalentTo(preview.WouldSend, CollectionOrdering.Matching);
    }

    /// <summary>
    /// The scope and the choice are part of the digest: the plan of one dossier is not the plan of its index, and the
    /// plan with the choice is not the plan without it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Plan_WithAnotherScopeOrChoice_GivesAnotherDigest(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = WithLocalWork();

        // Act
        PublishPlan whole = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        PublishPlan one = await places.Pairing.PlanAsync(s_index, s_dossier, false, cancellationToken);
        PublishPlan mine = await places.Pairing.PlanAsync(s_index, s_dossier, true, cancellationToken);

        // Assert
        await Assert.That(new[] { whole.Digest, one.Digest, mine.Digest }.Distinct().Count()).IsEqualTo(3);
    }

    /// <summary>
    /// The text of a plan reads back as the address, the choice and the digest, for an index and for one dossier.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Plan_Text_ReadsBackAsAddressChoiceAndDigest(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = WithLocalWork();
        PublishPlan whole = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        PublishPlan mine = await places.Pairing.PlanAsync(s_index, s_dossier, true, cancellationToken);

        // Act
        PublishPlanReference? readWhole = PublishPlanText.Read(whole.ToText());
        PublishPlanReference? readMine = PublishPlanText.Read(mine.ToText());

        // Assert
        await Assert.That(whole.Digest).IsEqualTo("24959217EB9AEA1B81605AD51BD46FE870809BFCA72589302F919233875B0894");
        await Assert.That(readWhole).IsEqualTo(new PublishPlanReference(s_index, null, false, whole.Digest));
        await Assert.That(readMine).IsEqualTo(new PublishPlanReference(s_index, s_dossier, true, mine.Digest));
        await Assert.That(whole.ToText()).IsEqualTo($"publish-v1.plain.{whole.Digest}@epic://index/5f1c2c1e-8b0a-4f43-9f55-0f6b9d2f7a10/designs");
    }

    /// <summary>
    /// A plan changes nothing on this PC and nothing on the host, also when it reads the sources of the dossiers it
    /// would send.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Plan_WithThingsToSendAndToLeave_WritesNothingInEitherPlace(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = WithLocalWork();
        places.ThisPc.HasDocument(s_index, Second, Reports, "clash.md", PairedPlaces.Bytes("# Mine"));
        places.Host.HasDocument(s_index, "ccccccc3", Reports, "clash.md", PairedPlaces.Bytes("# Theirs"));

        // Act
        PublishPlan whole = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        await places.Pairing.PlanAsync(s_index, s_dossier, true, cancellationToken);

        // Assert
        await Assert.That((whole.WouldSend.Count > 0, whole.WouldLeave.Count > 0)).IsEqualTo((true, true));
        await Assert.That((places.ThisPc.Writes, places.Host.Writes)).IsEqualTo((0, 0));
    }

    /// <summary>
    /// An installation can be connected to another host and keep its database. The plan for one host is not the plan for
    /// another that holds the same, so a receipt that is kept for the first is never found for the second.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Plan_ForAnotherHostThatHoldsTheSame_HasAnotherDigest(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = WithLocalWork();
        IndexPairing For(string hostAddress) => new(places.ThisPc, places.Host, hostAddress);

        // Act
        PublishPlan first = await For("https://one.test").PlanAsync(s_index, null, false, cancellationToken);
        PublishPlan again = await For("https://one.test").PlanAsync(s_index, null, false, cancellationToken);
        PublishPlan second = await For("https://two.test").PlanAsync(s_index, null, false, cancellationToken);

        // Assert
        await Assert.That(again.Digest).IsEqualTo(first.Digest);
        await Assert.That(second.Digest).IsNotEqualTo(first.Digest);
        await Assert.That(second.WouldSend).IsEquivalentTo(first.WouldSend);
    }

    /// <summary>
    /// The plan that one person was asked about is not the plan of another who signed in since, although the two places
    /// hold the same. So a yes that comes back in a later call sends nothing as the second person.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C11")]
    public async Task Plan_AfterSomebodyElseSignedIn_HasAnotherDigest(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = WithLocalWork();
        string? person = "first";
        var sut = new IndexPairing(places.ThisPc, places.Host, "https://one.test", () => person);

        // Act
        PublishPlan first = await sut.PlanAsync(s_index, null, false, cancellationToken);
        PublishPlan again = await sut.PlanAsync(s_index, null, false, cancellationToken);
        person = "second";
        PublishPlan second = await sut.PlanAsync(s_index, null, false, cancellationToken);

        // Assert
        await Assert.That(again.Digest).IsEqualTo(first.Digest);
        await Assert.That(second.Digest).IsNotEqualTo(first.Digest);
    }

    /// <summary>
    /// A plan is refused when the host does not offer an operation that its publish needs, whether or not the host has
    /// the index already.
    /// </summary>
    /// <param name="missing">The operation that the host does not offer.</param>
    /// <param name="onTheHost">Whether the host holds the index.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [Arguments(IndexContractOperations.ListDossiers, false)]
    [Arguments(IndexContractOperations.AdmitDocument, false)]
    [Arguments(IndexContractOperations.AdmitDocument, true)]
    [Arguments(IndexContractOperations.SaveDossier, false)]
    [Arguments(IndexContractOperations.SaveDossier, true)]
    public async Task Plan_ForAHostThatDoesNotOfferWhatThePublishNeeds_IsRefused(string missing, bool onTheHost, CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces(onTheHost: onTheHost);
        places.ThisPc.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "Hosted MCP", First));
        places.Host.Offered = [.. IndexContractOperations.All.Where(operation => operation != missing)];

        // Act
        Func<Task> act = () => places.Pairing.PlanAsync(s_index, null, false, cancellationToken);

        // Assert
        IndexRuleException error = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That(error.Message).IsEqualTo(InMemoryPlace.NotOffered);
    }

    /// <summary>
    /// A host is asked only for what the publish would send: one that cannot save a dossier still gets a folder and a
    /// document.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Plan_WithoutADossierForAHostThatCannotSaveOne_WouldSendTheRest(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.ThisPc.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        places.Host.Offered = [.. IndexContractOperations.All.Where(operation => operation != IndexContractOperations.SaveDossier)];

        // Act
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);

        // Assert
        await Assert.That(plan.WouldSend.Select(step => step.Kind)).IsEquivalentTo([PairedKind.Folder, PairedKind.Document], CollectionOrdering.Matching);
    }

    /// <summary>
    /// A comparison of what only the host holds comes without a plan, from one reading of each place.
    /// </summary>
    /// <param name="onThisPc">Whether this PC holds the index, and only the dossier is missing.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task CompareWithPlan_OfWhatOnlyTheHostHolds_HasNoPlanAndReadsEachPlaceOnce(bool onThisPc, CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces(onThisPc: onThisPc);
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null));

        // Act
        ComparedPlan compared = await places.Pairing.CompareWithPlanAsync(s_index, s_dossier, false, cancellationToken);

        // Assert
        await Assert.That(compared.Plan).IsNull();
        await Assert.That(PairedPlaces.Thing(compared.Comparison, PairedKind.Dossier, "Hosted MCP").State).IsEqualTo(PairedState.OnlyOnHost);
        await Assert.That((places.ThisPc.CatalogReads, places.Host.CatalogReads)).IsEqualTo((1, 1));
    }

    /// <summary>
    /// A comparison with its plan names the plan that a publish computes again for the same state.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task CompareWithPlan_OfLocalWork_HasThePlanOfAPublish(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = WithLocalWork();

        // Act
        ComparedPlan compared = await places.Pairing.CompareWithPlanAsync(s_index, null, false, cancellationToken);
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);

        // Assert
        await Assert.That(compared.Plan!.ToText()).IsEqualTo(plan.ToText());
        await Assert.That(compared.Plan!.WouldSend).IsEquivalentTo(plan.WouldSend, CollectionOrdering.Matching);
        await Assert.That(compared.Comparison).IsSameReferenceAs(compared.Plan.Comparison);
    }

    /// <summary>
    /// A host that does not take what a publish would send can still be compared with and fetched from. The plan then
    /// sends nothing and gives each thing the reason.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task CompareWithPlan_ForAHostThatTakesNoDocument_ComparesAndWouldSendNothing(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = WithLocalWork();
        places.Host.Offered = [.. IndexContractOperations.All.Where(operation => operation != IndexContractOperations.AdmitDocument)];

        // Act
        ComparedPlan compared = await places.Pairing.CompareWithPlanAsync(s_index, null, false, cancellationToken);

        // Assert
        await Assert.That(PairedPlaces.Thing(compared.Comparison, PairedKind.Document, "adr-0042.md").State).IsEqualTo(PairedState.OnlyLocal);
        await Assert.That(compared.Plan!.WouldSend).IsEmpty();
        await Assert.That(compared.Plan.WouldLeave.Select(step => (step.Kind, step.Fate, step.Reason))).IsEquivalentTo(new[]
        {
            (PairedKind.Folder, TransferFate.Left, (string?)InMemoryPlace.NotOffered),
            (PairedKind.Document, TransferFate.Left, (string?)InMemoryPlace.NotOffered),
            (PairedKind.Dossier, TransferFate.Left, (string?)InMemoryPlace.NotOffered)
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// The choice to publish the local version is a choice for one dossier: a plan of a whole index with it is refused.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Plan_WithPublishMineAndNoDossier_IsRefused(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = WithLocalWork();

        // Act
        Func<Task> act = () => places.Pairing.PlanAsync(s_index, null, true, cancellationToken);

        // Assert
        IndexRuleException error = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That((error.Message, error.Member)).IsEqualTo((PairingTexts.PublishMineNeedsADossier, (string?)"publishMine"));
    }

    /// <summary>
    /// A plan for an index that this PC does not hold is not found: there is nothing to publish.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Plan_WhenThisPcDoesNotHoldTheIndex_IsNotFound(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces(onThisPc: false);

        // Act
        Func<Task> act = () => places.Pairing.PlanAsync(s_index, null, false, cancellationToken);

        // Assert
        IndexNotFoundException error = (await Assert.That(act).ThrowsExactly<IndexNotFoundException>())!;
        await Assert.That(error.Message).IsEqualTo(PairingTexts.NoIndexOnThisPc);
    }

    /// <summary>
    /// A plan for one dossier that this PC does not hold is not found, also when the host holds it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Plan_OneDossierThatThisPcDoesNotHold_IsNotFound(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null));

        // Act
        Func<Task> act = () => places.Pairing.PlanAsync(s_index, s_dossier, false, cancellationToken);

        // Assert
        IndexNotFoundException error = (await Assert.That(act).ThrowsExactly<IndexNotFoundException>())!;
        await Assert.That(error.Message).IsEqualTo(PairingTexts.NoDossierOnThisPc);
    }

    /// <summary>
    /// When the host has no workspace with the ID of the index, nothing would be sent and everything is left with that
    /// reason.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Plan_WhenTheHostHasNoSuchWorkspace_LeavesEverythingWithThatReason(CancellationToken cancellationToken)
    {
        // Arrange
        var thisPc = new InMemoryPlace();
        thisPc.HasWorkspace(PairedPlaces.Workspace);
        thisPc.HasIndex(s_index);
        thisPc.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        thisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "Hosted MCP", First));
        var host = new InMemoryPlace();
        var sut = new IndexPairing(thisPc, host);

        // Act
        PublishPlan plan = await sut.PlanAsync(s_index, null, false, cancellationToken);

        // Assert
        // Nothing can go there, so the host is not asked what it takes: a host that cannot answer that still gets a plan.
        await Assert.That(host.RoomQuestions).IsEqualTo(0);
        await Assert.That(plan.WouldSend).IsEmpty();
        await Assert.That(plan.WouldLeave.Select(step => (step.Kind, step.Fate, step.Reason))).IsEquivalentTo(new[]
        {
            (PairedKind.Index, TransferFate.Left, (string?)"The host has no workspace with this ID, so nothing can be published there."),
            (PairedKind.Folder, TransferFate.Left, (string?)"The host has no workspace with this ID, so nothing can be published there."),
            (PairedKind.Document, TransferFate.Left, (string?)"The host has no workspace with this ID, so nothing can be published there."),
            (PairedKind.Dossier, TransferFate.Left, (string?)"The host has no workspace with this ID, so nothing can be published there.")
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// With the choice to publish the local version, a dossier that changed in both places would be sent as a new
    /// revision after the newest of the host. Its ID follows from the local revision, so a plan that is computed again
    /// names the same revision, also after the host got a newer one.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Plan_WithPublishMine_WouldSendARevisionDerivedFromTheLocalOne(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.BothHaveRevision(PairedPlaces.Draft(s_dossier, s_one, null));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_two, s_one));
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_three, s_one));

        // Act
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, s_dossier, true, cancellationToken);
        PublishPlan again = await places.Pairing.PlanAsync(s_index, s_dossier, true, cancellationToken);
        Guid newer = new("77777777-7777-4777-8777-777777777777");
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, newer, s_three));
        PublishPlan later = await places.Pairing.PlanAsync(s_index, s_dossier, true, cancellationToken);

        // Assert
        TransferStep step = plan.WouldSend.Single();
        await Assert.That((step.Kind, step.Fate, step.PreviousRevision)).IsEqualTo((PairedKind.Dossier, TransferFate.Done, (Guid?)s_three));
        await Assert.That(step.Revision).IsEqualTo(PublishPlanner.RevisionOfMine(s_dossier, s_two));
        await Assert.That(new Guid?[] { null, Guid.Empty, s_one, s_two, s_three }.Contains(step.Revision)).IsFalse();
        await Assert.That(again.WouldSend.Single().Revision).IsEqualTo(step.Revision);
        await Assert.That((later.WouldSend.Single().PreviousRevision, later.WouldSend.Single().Revision)).IsEqualTo(((Guid?)newer, step.Revision));
        await Assert.That(later.Digest).IsNotEqualTo(plan.Digest);
        await Assert.That((plan.PublishMine, plan.WouldLeave.Count)).IsEqualTo((true, 0));
    }

    /// <summary>
    /// The plan reuses source evidence for one comparison and verifies it again on a later call.
    /// </summary>
    [Test]
    public async Task Plan_OneDossierReadsItsSourcesOncePerComparison(CancellationToken cancellationToken)
    {
        PairedPlaces places = WithLocalWork();
        for (int attempt = 1; attempt <= 2; attempt++)
        {
            PublishPlan plan = await places.Pairing.PlanAsync(s_index, s_dossier, false, cancellationToken);
            await Assert.That(plan.WouldSend.Count).IsGreaterThan(0);
            await Assert.That(places.ThisPc.OriginalReads).IsEqualTo(0);
            // One read for the local head and one to check that the host head is retained here.
            await Assert.That(places.ThisPc.DossierReads).IsEqualTo(attempt * 2);
        }
    }

    // An index in both places with a document and a second revision of a dossier that only this PC has.
    private static PairedPlaces WithLocalWork()
    {
        var places = new PairedPlaces();
        places.BothHaveRevision(PairedPlaces.Draft(s_dossier, s_one, null));
        places.ThisPc.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_two, s_one, "Hosted MCP", First));
        return places;
    }
}
