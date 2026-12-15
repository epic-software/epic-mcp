using Epic.Index;
using Epic.Index.Domain;
using Epic.Index.Pairing;
using Epic.Testing;

namespace Epic.ContractTests.Pairing;

/// <summary>
/// Verifies a publish: it sends the index, the folders, the documents and the newest revision of each dossier that a
/// plan names, asks leave before each write to the host, leaves what the plan left, and reports a run that stopped
/// with what it had sent.
/// </summary>
/// <remarks>
/// Each test stores its case in two places in memory, plans through the pairing and publishes the plan. The host
/// counts the writes it is asked for and can be told to throttle one.
/// </remarks>
[Property("Boundary", "Contract")]
public sealed class IndexPublishTests
{
    private const string Reports = "Reports";
    private const string First = "aaaaaaa1";
    private const string Second = "bbbbbbb2";
    private const string Third = "ccccccc3";
    private static readonly IndexDestination s_index = PairedPlaces.Index;
    private static readonly Guid s_dossier = new("0d5b1c7e-52f1-4d0a-9d3b-6f1a2b3c4d5e");
    private static readonly Guid s_one = new("11111111-1111-4111-8111-111111111111");
    private static readonly Guid s_two = new("22222222-2222-4222-8222-222222222222");
    private static readonly Guid s_three = new("33333333-3333-4333-8333-333333333333");
    private static readonly Guid s_other = new("7c2e9a4b-1d3f-4e5a-b6c7-d8e9f0a1b2c3");
    private static readonly Guid s_otherRevision = new("44444444-4444-4444-8444-444444444444");
    private static readonly Action s_allowed = () => { };

    /// <summary>
    /// A restored document can keep its ID, metadata and byte count. Its changed bytes still require a new plan.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C27")]
    public async Task Publish_APlanForAnotherCopyOfTheLocalDocument_LeavesTheRestoredBytes(CancellationToken cancellationToken)
    {
        var places = new PairedPlaces();
        places.ThisPc.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        places.Host.HasFolder(s_index, Reports);
        PublishPlan before = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);

        places.ThisPc.RestoresDocument(s_index, First, PairedPlaces.Bytes("# ADR 24"));
        PublishPlan after = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        IndexTransfer transfer = await places.Pairing.PublishAsync(before, s_allowed, cancellationToken);

        await Assert.That(after.Digest).IsNotEqualTo(before.Digest);
        await Assert.That(places.Host.Writes).IsEqualTo(0);
        await Assert.That(transfer.ComparisonPassed).IsTrue();
        await Assert.That(transfer.Steps.Single().Reason).IsEqualTo(PairingTexts.ChangedSinceComparison);
    }

    /// <summary>
    /// A restore can preserve the listed revision and title while changing the page the person approved.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C27")]
    public async Task Publish_SameDossierRevisionWithDifferentContent_RequiresANewPlan(CancellationToken cancellationToken)
    {
        DossierDraft draft = PairedPlaces.Draft(s_dossier, s_one, null);
        var original = new PairedPlaces();
        original.ThisPc.HasRevision(s_index, draft);
        PublishPlan plan = await original.Pairing.PlanAsync(s_index, null, false, cancellationToken);

        var restored = new PairedPlaces();
        restored.ThisPc.HasRevision(s_index, draft with { MainPage = draft.MainPage with { Markdown = "Replacement" } });
        PublishPlan current = await restored.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        IndexTransfer transfer = await restored.Pairing.PublishAsync(plan, s_allowed, cancellationToken);

        await Assert.That(current.Digest).IsNotEqualTo(plan.Digest);
        await Assert.That(transfer.ComparisonPassed).IsTrue();
        await Assert.That(restored.Host.Writes).IsEqualTo(0);
    }

    /// <summary>
    /// Once the approved content changes, a later independent document also needs fresh approval.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C27")]
    public async Task Publish_FirstDocumentChanged_StopsBeforeTheNextWrite(CancellationToken cancellationToken)
    {
        var places = new PairedPlaces();
        places.Host.HasFolder(s_index, Reports);
        places.ThisPc.HasDocument(s_index, First, Reports, "a.md", PairedPlaces.Bytes("A"));
        places.ThisPc.HasDocument(s_index, Second, Reports, "b.md", PairedPlaces.Bytes("B"));
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        places.ThisPc.RestoresDocument(s_index, plan.WouldSend[0].Id, PairedPlaces.Bytes("C"));

        IndexTransfer transfer = await places.Pairing.PublishAsync(plan, s_allowed, cancellationToken);

        await Assert.That(transfer.Unattempted).IsEqualTo(1);
        await Assert.That(places.Host.Writes).IsEqualTo(0);
        await Assert.That(transfer.Steps[0].Reason).IsEqualTo(PairingTexts.ChangedSinceComparison);
    }

    /// <summary>
    /// A missing original or draft invalidates approval for every later write.
    /// </summary>
    [Test]
    [Arguments(PairedKind.Document)]
    [Arguments(PairedKind.Dossier)]
    [EpicRequirement("REQ-C27")]
    public async Task Publish_FirstItemMissingAfterRestore_StopsBeforeTheNextWrite(PairedKind kind, CancellationToken cancellationToken)
    {
        var original = new PairedPlaces();
        var restored = new PairedPlaces();
        if (kind == PairedKind.Document)
        {
            original.Host.HasFolder(s_index, Reports);
            restored.Host.HasFolder(s_index, Reports);
            original.ThisPc.HasDocument(s_index, First, Reports, "a.md", PairedPlaces.Bytes("A"));
            original.ThisPc.HasDocument(s_index, Second, Reports, "b.md", PairedPlaces.Bytes("B"));
            restored.ThisPc.HasDocument(s_index, Second, Reports, "b.md", PairedPlaces.Bytes("B"));
        }
        else
        {
            original.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "A"));
            original.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_other, s_otherRevision, null, "B"));
            restored.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_other, s_otherRevision, null, "B"));
        }

        PublishPlan plan = await original.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        int charges = 0;
        IndexTransfer transfer = await restored.Pairing.PublishAsync(plan, () => charges++, cancellationToken);

        await Assert.That(transfer.Stopped).IsTypeOf<IndexRuleException>();
        await Assert.That(transfer.ComparisonPassed).IsTrue();
        await Assert.That(transfer.Steps.Select(step => step.Reason)).IsEquivalentTo(
            new string?[] { PairingTexts.ChangedSinceComparison, PairingTexts.RunStopped }, CollectionOrdering.Matching);
        await Assert.That((restored.Host.Writes, charges)).IsEqualTo((0, 0));
    }

    /// <summary>
    /// A publish of an index that the host does not hold makes the index there and sends the folders, the documents
    /// under their IDs with their bytes, and one revision of the dossier, however many revisions were saved locally.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Publish_AnIndexOnlyOnThisPc_SendsIndexFoldersDocumentsAndOneRevisionOfTheDossier(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces(onTheHost: false);
        byte[] original = [0xEF, 0xBB, 0xBF, .. PairedPlaces.Bytes("# ADR 42\r\n")];
        places.ThisPc.HasDocument(s_index, First, Reports, "adr-0042.md", original, "ADR 42", "Why the gateway times out.");
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "Hosted MCP", First));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_two, s_one, "Hosted MCP", First));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_three, s_two, "Hosted MCP", First));
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);

        // Act
        IndexTransfer transfer = await places.Pairing.PublishAsync(plan, s_allowed, cancellationToken);

        // Assert
        await Assert.That(transfer.Steps).IsEquivalentTo(
        [
            new TransferStep(PairedKind.Index, "designs", "Technical designs", TransferFate.Done),
            new TransferStep(PairedKind.Folder, Reports, Reports, TransferFate.Done),
            new TransferStep(PairedKind.Document, First, "adr-0042.md", TransferFate.Done) { Folder = Reports },
            new TransferStep(PairedKind.Dossier, s_dossier.ToString("D"), "Hosted MCP", TransferFate.Done, null, null, s_three)
        ], CollectionOrdering.Matching);
        await Assert.That(transfer.Stopped).IsNull();
        IndexCatalog catalog = await places.Host.CatalogAsync(cancellationToken);
        await Assert.That(catalog.Indexes).IsEquivalentTo([new IndexEntry(PairedPlaces.Workspace, "designs", "Technical designs", "What was decided, and why.")]);
        IndexSources onHost = await places.Host.SourcesAsync(PairedPlaces.Workspace, "designs", cancellationToken);
        IndexDocument document = onHost.Documents.Single();
        await Assert.That((onHost.Folders.Single().Name, document.Id, document.OriginalFileName, document.Title, document.Description, document.Size))
            .IsEqualTo((Reports, First, "adr-0042.md", "ADR 42", "Why the gateway times out.", (long)original.Length));
        await Assert.That(await places.Host.ReadOriginalAsync(PairedPlaces.Workspace, "designs", First, cancellationToken)).IsEquivalentTo(original, CollectionOrdering.Matching);
        await Assert.That(places.Host.RevisionsOf(s_index, s_dossier)).IsEquivalentTo([s_three]);
        await Assert.That(places.ThisPc.Writes).IsEqualTo(0);
    }

    /// <summary>
    /// A document that was uploaded without a title is sent with the title that follows from its filename, also when
    /// that is longer than a title that is given may be.
    /// </summary>
    /// <param name="length">The length of the filename without its ending.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [Arguments(200)]
    [Arguments(201)]
    [Arguments(252)]
    public async Task Publish_ADocumentWithALongFileNameAndNoTitle_SendsIt(int length, CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        string stem = new('a', length);
        places.ThisPc.HasDocument(s_index, First, Reports, stem + ".md", PairedPlaces.Bytes("# ADR 42"));
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);

        // Act
        IndexTransfer transfer = await places.Pairing.PublishAsync(plan, s_allowed, cancellationToken);

        // Assert
        await Assert.That(transfer.Steps.Select(step => step.Fate)).IsEquivalentTo([TransferFate.Done, TransferFate.Done]);
        IndexSources onHost = await places.Host.SourcesAsync(PairedPlaces.Workspace, "designs", cancellationToken);
        await Assert.That(onHost.Documents.Single().Title).IsEqualTo(stem);
    }

    /// <summary>
    /// A publish sends the title and the description that the plan holds. What was saved on this PC after the plan is
    /// not sent under it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Publish_ADocumentWithASummaryThatCameAfterThePlan_SendsWhatThePlanHolds(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.ThisPc.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"), "ADR 42", "Why the gateway times out.");
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        places.ThisPc.HasSummary(s_index, First, "Not for the host", "Not for the host.");

        // Act
        await places.Pairing.PublishAsync(plan, s_allowed, cancellationToken);

        // Assert
        IndexSources onHost = await places.Host.SourcesAsync(PairedPlaces.Workspace, "designs", cancellationToken);
        IndexDocument document = onHost.Documents.Single();
        await Assert.That((document.Title, document.Description)).IsEqualTo(("ADR 42", "Why the gateway times out."));
    }

    /// <summary>
    /// Leave is asked once before each write to the host: at each call the host has had exactly the writes of the
    /// steps before it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Publish_BeforeEachWriteToTheHost_AsksLeaveOnce(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces(onTheHost: false);
        places.ThisPc.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "Hosted MCP", First));
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        List<int> writesOfTheHostAtEachCall = [];

        // Act
        await places.Pairing.PublishAsync(plan, () => writesOfTheHostAtEachCall.Add(places.Host.Writes), cancellationToken);

        // Assert
        await Assert.That(writesOfTheHostAtEachCall).IsEquivalentTo([0, 1, 2, 3], CollectionOrdering.Matching);
        await Assert.That(places.Host.Writes).IsEqualTo(4);
    }

    /// <summary>
    /// A dossier where this PC is ahead goes to the host as one revision after the newest of the host. The local
    /// revisions between are not sent, and nothing is written on this PC.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Publish_ADossierWhereThisPcIsAhead_SendsOnlyItsNewestRevision(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.BothHaveRevision(PairedPlaces.Draft(s_dossier, s_one, null));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_two, s_one));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_three, s_two));
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);

        // Act
        IndexTransfer transfer = await places.Pairing.PublishAsync(plan, s_allowed, cancellationToken);

        // Assert
        await Assert.That(transfer.Steps).IsEquivalentTo(
            [new TransferStep(PairedKind.Dossier, s_dossier.ToString("D"), "Hosted MCP", TransferFate.Done, null, s_one, s_three)]);
        await Assert.That(places.Host.RevisionsOf(s_index, s_dossier)).IsEquivalentTo([s_one, s_three], CollectionOrdering.Matching);
        DossierRead newest = await places.Host.ReadDossierAsync(PairedPlaces.Workspace, "designs", s_dossier, null, cancellationToken);
        await Assert.That(newest.MainPage.Markdown).IsEqualTo($"Written as revision {s_three:D}.");
        await Assert.That((places.Host.Writes, places.ThisPc.Writes)).IsEqualTo((1, 0));
    }

    /// <summary>
    /// A publish that the host throttles halfway keeps what it sent, reports the rest as left and names what stopped
    /// it. A new plan afterwards names only the rest, and its publish creates nothing twice.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Publish_ThatTheHostThrottlesHalfway_ReportsWhatWasSentAndANewPlanSendsTheRest(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = WithTwoDocumentsAndADossier();
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        places.Host.ThrottleWrite(3);

        // Act
        IndexTransfer stopped = await places.Pairing.PublishAsync(plan, s_allowed, cancellationToken);
        PublishPlan rest = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        IndexTransfer finished = await places.Pairing.PublishAsync(rest, s_allowed, cancellationToken);

        // Assert
        await Assert.That(stopped.Stopped).IsTypeOf<IndexThrottledException>();
        await Assert.That(stopped.Steps).IsEquivalentTo(
        [
            new TransferStep(PairedKind.Folder, Reports, Reports, TransferFate.Done),
            new TransferStep(PairedKind.Document, First, "adr-0042.md", TransferFate.Done) { Folder = Reports },
            new TransferStep(PairedKind.Document, Second, "adr-0043.md", TransferFate.Left, PairingTexts.StepFailed) { Folder = Reports },
            new TransferStep(PairedKind.Dossier, s_dossier.ToString("D"), "Hosted MCP", TransferFate.Left, PairingTexts.RunStopped)
        ], CollectionOrdering.Matching);
        await Assert.That(rest.WouldSend.Select(step => step.Name)).IsEquivalentTo(["adr-0043.md", "Hosted MCP"], CollectionOrdering.Matching);
        await Assert.That(finished.Stopped).IsNull();
        await Assert.That(finished.Steps.Select(step => (step.Kind, step.Fate))).IsEquivalentTo(new[]
        {
            (PairedKind.Document, TransferFate.Done),
            (PairedKind.Dossier, TransferFate.Done)
        }, CollectionOrdering.Matching);
        IndexSources onHost = await places.Host.SourcesAsync(PairedPlaces.Workspace, "designs", cancellationToken);
        await Assert.That((onHost.Folders.Count, onHost.Documents.Count, places.Host.Writes)).IsEqualTo((1, 2, 5));
        await Assert.That(places.Host.RevisionsOf(s_index, s_dossier)).IsEquivalentTo([s_one]);
    }

    /// <summary>
    /// Every step is safe to repeat: the same plan, published again after a stop, finds what was sent already there
    /// and sends the rest.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Publish_OfTheSamePlanAfterAStop_FindsWhatWasSentAlreadyThere(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = WithTwoDocumentsAndADossier();
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        places.Host.ThrottleWrite(3);
        await places.Pairing.PublishAsync(plan, s_allowed, cancellationToken);

        // Act
        IndexTransfer again = await places.Pairing.PublishAsync(plan, s_allowed, cancellationToken);

        // Assert
        await Assert.That(again.Steps).IsEquivalentTo(
        [
            new TransferStep(PairedKind.Folder, Reports, Reports, TransferFate.AlreadyThere),
            new TransferStep(PairedKind.Document, First, "adr-0042.md", TransferFate.AlreadyThere) { Folder = Reports },
            new TransferStep(PairedKind.Document, Second, "adr-0043.md", TransferFate.Done) { Folder = Reports },
            new TransferStep(PairedKind.Dossier, s_dossier.ToString("D"), "Hosted MCP", TransferFate.Done, null, null, s_one)
        ], CollectionOrdering.Matching);
        IndexSources onHost = await places.Host.SourcesAsync(PairedPlaces.Workspace, "designs", cancellationToken);
        await Assert.That((onHost.Folders.Count, onHost.Documents.Count)).IsEqualTo((1, 2));
        await Assert.That(places.Host.RevisionsOf(s_index, s_dossier)).IsEquivalentTo([s_one]);
    }

    /// <summary>
    /// A publish that is refused leave for a write stops there: the write does not reach the host, what was sent
    /// before stays, the rest is left, and the refusal is what stopped the run. A new plan afterwards sends the rest.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Publish_ThatIsRefusedLeaveHalfway_ReportsWhatWasSentAndANewPlanSendsTheRest(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = WithTwoDocumentsAndADossier();
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        var refusal = new InvalidOperationException("The budget of this publish is spent.");
        int asked = 0;

        void LeaveForTwoWrites()
        {
            if (++asked == 3)
            {
                throw refusal;
            }
        }

        // Act
        IndexTransfer stopped = await places.Pairing.PublishAsync(plan, LeaveForTwoWrites, cancellationToken);
        int writesOfTheHost = places.Host.Writes;
        PublishPlan rest = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        IndexTransfer finished = await places.Pairing.PublishAsync(rest, s_allowed, cancellationToken);

        // Assert
        await Assert.That(stopped.Stopped).IsSameReferenceAs(refusal);
        await Assert.That(stopped.Steps).IsEquivalentTo(
        [
            new TransferStep(PairedKind.Folder, Reports, Reports, TransferFate.Done),
            new TransferStep(PairedKind.Document, First, "adr-0042.md", TransferFate.Done) { Folder = Reports },
            new TransferStep(PairedKind.Document, Second, "adr-0043.md", TransferFate.Left, PairingTexts.RunStopped) { Folder = Reports },
            new TransferStep(PairedKind.Dossier, s_dossier.ToString("D"), "Hosted MCP", TransferFate.Left, PairingTexts.RunStopped)
        ], CollectionOrdering.Matching);
        await Assert.That((asked, writesOfTheHost)).IsEqualTo((3, 2));
        await Assert.That(finished.Steps.Select(step => (step.Name, step.Fate))).IsEquivalentTo(new[]
        {
            ("adr-0043.md", TransferFate.Done),
            ("Hosted MCP", TransferFate.Done)
        }, CollectionOrdering.Matching);
        IndexSources onHost = await places.Host.SourcesAsync(PairedPlaces.Workspace, "designs", cancellationToken);
        await Assert.That((onHost.Folders.Count, onHost.Documents.Count)).IsEqualTo((1, 2));
        await Assert.That(places.Host.RevisionsOf(s_index, s_dossier)).IsEquivalentTo([s_one]);
    }

    /// <summary>
    /// A publish to a host that does not offer an operation of the plan is refused before leave is asked for any write,
    /// also when the index is there and the first steps could go.
    /// </summary>
    /// <param name="onTheHost">Whether the host holds the index.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Publish_ToAHostThatDoesNotOfferWhatThePlanNeeds_IsRefusedBeforeLeaveIsAsked(bool onTheHost, CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces(onTheHost: onTheHost);
        places.ThisPc.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        places.Host.Offered = IndexContractOperations.FirstSlice;
        int asked = 0;

        // Act
        Func<Task> act = () => places.Pairing.PublishAsync(plan, () => asked++, cancellationToken);

        // Assert
        IndexRuleException error = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That((error.Message, asked, places.Host.Writes)).IsEqualTo((InMemoryPlace.NotOffered, 0, 0));
    }

    /// <summary>
    /// A cancellation that the leave for a write raises is thrown, and is not reported as a run that stopped.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Publish_WhenAskingLeaveIsCancelled_ThrowsTheCancellation(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = WithTwoDocumentsAndADossier();
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);

        // Act
        Func<Task> act = () => places.Pairing.PublishAsync(plan, () => throw new OperationCanceledException(), cancellationToken);

        // Assert
        await Assert.That(act).Throws<OperationCanceledException>();
        await Assert.That(places.Host.Writes).IsEqualTo(0);
    }

    /// <summary>
    /// After a publish that left nothing, a comparison reports no difference, and a new plan has nothing to send.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Publish_ThatLeftNothing_IsFollowedByAComparisonWithoutADifference(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces(onTheHost: false);
        places.ThisPc.HasFolder(s_index, "Empty");
        places.ThisPc.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        places.ThisPc.HasDocument(s_index, Second, "Notes", "meeting.md", PairedPlaces.Bytes("# Meeting"));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "Hosted MCP", First));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_two, s_one, "Hosted MCP", First, Second));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_other, s_otherRevision, null, "Other dossier"));
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);

        // Act
        IndexTransfer transfer = await places.Pairing.PublishAsync(plan, s_allowed, cancellationToken);

        // Assert
        await Assert.That(transfer.Steps.Where(step => step.Fate != TransferFate.Done)).IsEmpty();
        await Assert.That(transfer.FellShort).IsFalse();
        IndexComparison after = await places.Pairing.CompareAsync(s_index, null, cancellationToken);
        await Assert.That(after.Things.Count).IsEqualTo(8);
        await Assert.That(after.Things.Where(thing => thing.State != PairedState.Same)).IsEmpty();
        PublishPlan next = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        await Assert.That((next.WouldSend.Count, next.WouldLeave.Count)).IsEqualTo((0, 0));
    }

    /// <summary>
    /// A dossier that changed in both places is left by a publish without the choice, with the reason, and the host
    /// is not written to.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Publish_ADossierThatChangedInBothPlaces_IsLeftWithoutTheChoice(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = ChangedInBoth();
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, s_dossier, false, cancellationToken);

        // Act
        IndexTransfer transfer = await places.Pairing.PublishAsync(plan, s_allowed, cancellationToken);

        // Assert
        await Assert.That(transfer.Steps).IsEquivalentTo([new TransferStep(PairedKind.Dossier, s_dossier.ToString("D"), "Hosted MCP",
            TransferFate.Left, PairingTexts.ChangedInBoth, s_three)]);
        await Assert.That(places.Host.RevisionsOf(s_index, s_dossier)).IsEquivalentTo([s_one, s_three], CollectionOrdering.Matching);
        await Assert.That((transfer.StoredSomething, places.Host.Writes, places.ThisPc.Writes)).IsEqualTo((false, 0, 0));
    }

    /// <summary>
    /// With the choice to publish the local version, the host gets it as the next revision after its own newest one,
    /// which stays readable, and the same revision is saved on this PC, so both places end on one revision.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Publish_WithPublishMine_SavesTheLocalVersionAfterTheNewestOfTheHostAndOnThisPc(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = ChangedInBoth();
        Guid mine = PublishPlanner.RevisionOfMine(s_dossier, s_two);
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, s_dossier, true, cancellationToken);
        int asked = 0;

        // Act
        IndexTransfer transfer = await places.Pairing.PublishAsync(plan, () => asked++, cancellationToken);

        // Assert
        await Assert.That(transfer.Steps).IsEquivalentTo(
            [new TransferStep(PairedKind.Dossier, s_dossier.ToString("D"), "Hosted MCP", TransferFate.Done, null, s_three, mine)]);
        await Assert.That(transfer.Stopped).IsNull();
        await Assert.That(asked).IsEqualTo(1);
        await Assert.That(places.Host.RevisionsOf(s_index, s_dossier)).IsEquivalentTo([s_one, s_three, mine], CollectionOrdering.Matching);
        await Assert.That(places.ThisPc.RevisionsOf(s_index, s_dossier)).IsEquivalentTo([s_one, s_two, mine], CollectionOrdering.Matching);
        DossierRead newestOnHost = await places.Host.ReadDossierAsync(PairedPlaces.Workspace, "designs", s_dossier, null, cancellationToken);
        DossierRead earlierOnHost = await places.Host.ReadDossierAsync(PairedPlaces.Workspace, "designs", s_dossier, s_three, cancellationToken);
        DossierRead newestHere = await places.ThisPc.ReadDossierAsync(PairedPlaces.Workspace, "designs", s_dossier, null, cancellationToken);
        await Assert.That((newestOnHost.MainPage.Markdown, earlierOnHost.MainPage.Markdown, newestHere.MainPage.Markdown))
            .IsEqualTo(($"Written as revision {s_two:D}.", $"Written as revision {s_three:D}.", $"Written as revision {s_two:D}."));
        await Assert.That((places.Host.Writes, places.ThisPc.Writes)).IsEqualTo((1, 1));
        IndexComparison after = await places.Pairing.CompareAsync(s_index, s_dossier, cancellationToken);
        await Assert.That(PairedPlaces.Thing(after, PairedKind.Dossier, "Hosted MCP").State).IsEqualTo(PairedState.Same);
    }

    /// <summary>
    /// When the host took the local version and this PC then does not take the same revision, the step stays sent,
    /// because the host has it, and the run reports what stopped it. A new plan has nothing to send, also with the
    /// choice, because the host holds the local version. A fetch without a choice brings both places to one revision.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Publish_WithPublishMineWhenThisPcDoesNotTakeTheRevision_ReportsItSentAndStops(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = ChangedInBoth();
        Guid mine = PublishPlanner.RevisionOfMine(s_dossier, s_two);
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, s_dossier, true, cancellationToken);
        places.ThisPc.ThrottleWrite(1);

        // Act
        IndexTransfer transfer = await places.Pairing.PublishAsync(plan, s_allowed, cancellationToken);
        IReadOnlyList<Guid> localAfterTheStop = places.ThisPc.RevisionsOf(s_index, s_dossier);
        PublishPlan next = await places.Pairing.PlanAsync(s_index, s_dossier, true, cancellationToken);
        IndexTransfer fetched = await places.Pairing.FetchAsync(s_index, s_dossier, false, cancellationToken);

        // Assert
        await Assert.That(transfer.Stopped).IsTypeOf<IndexThrottledException>();
        await Assert.That(transfer.Steps).IsEquivalentTo(
            [new TransferStep(PairedKind.Dossier, s_dossier.ToString("D"), "Hosted MCP", TransferFate.Done, null, s_three, mine)]);
        await Assert.That(localAfterTheStop).IsEquivalentTo([s_one, s_two], CollectionOrdering.Matching);
        await Assert.That(next.WouldSend).IsEmpty();
        await Assert.That(next.WouldLeave.Single().Reason).IsEqualTo(PairingTexts.HostIsAhead);
        await Assert.That(fetched.Steps).IsEquivalentTo(
            [new TransferStep(PairedKind.Dossier, s_dossier.ToString("D"), "Hosted MCP", TransferFate.Done, null, s_two, mine)]);
        await Assert.That(places.ThisPc.RevisionsOf(s_index, s_dossier)).IsEquivalentTo([s_one, s_two, mine], CollectionOrdering.Matching);
        await Assert.That(places.Host.RevisionsOf(s_index, s_dossier)).IsEquivalentTo([s_one, s_three, mine], CollectionOrdering.Matching);
    }

    /// <summary>
    /// The plan names the revision that the local version gets on the host, so the same plan, published again after
    /// this PC did not take that revision, saves the same one: the host holds it once, and this PC now has it too.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Publish_OfTheSamePlanWithPublishMineAfterAStop_SavesTheSameRevision(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = ChangedInBoth();
        Guid mine = PublishPlanner.RevisionOfMine(s_dossier, s_two);
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, s_dossier, true, cancellationToken);
        places.ThisPc.ThrottleWrite(1);
        await places.Pairing.PublishAsync(plan, s_allowed, cancellationToken);

        // Act
        IndexTransfer again = await places.Pairing.PublishAsync(plan, s_allowed, cancellationToken);

        // Assert
        await Assert.That(again.Stopped).IsNull();
        await Assert.That(places.Host.RevisionsOf(s_index, s_dossier)).IsEquivalentTo([s_one, s_three, mine], CollectionOrdering.Matching);
        await Assert.That(places.ThisPc.RevisionsOf(s_index, s_dossier)).IsEquivalentTo([s_one, s_two, mine], CollectionOrdering.Matching);
    }

    /// <summary>
    /// When the host took the local version and its answer was lost, the run stops with an unknown outcome and this PC
    /// saves nothing. The host is then found ahead, so a new plan with the choice sends nothing a second time.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Publish_WithPublishMineWhoseAnswerIsLost_IsNotSentASecondTime(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = ChangedInBoth();
        Guid mine = PublishPlanner.RevisionOfMine(s_dossier, s_two);
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, s_dossier, true, cancellationToken);
        places.Host.LoseAnswerOfWrite(1);

        // Act
        IndexTransfer transfer = await places.Pairing.PublishAsync(plan, s_allowed, cancellationToken);
        int localWrites = places.ThisPc.Writes;
        PublishPlan next = await places.Pairing.PlanAsync(s_index, s_dossier, true, cancellationToken);
        await places.Pairing.PublishAsync(next, s_allowed, cancellationToken);

        // Assert
        await Assert.That(transfer.Stopped).IsTypeOf<IndexCommitUnknownException>();
        await Assert.That(transfer.Steps).IsEquivalentTo(
            [new TransferStep(PairedKind.Dossier, s_dossier.ToString("D"), "Hosted MCP", TransferFate.Unconfirmed, PairingTexts.AnswerLost, s_three)]);
        await Assert.That(localWrites).IsEqualTo(0);
        await Assert.That((next.WouldSend.Count, places.Host.Writes)).IsEqualTo((0, 1));
        await Assert.That(places.Host.RevisionsOf(s_index, s_dossier)).IsEquivalentTo([s_one, s_three, mine], CollectionOrdering.Matching);
    }

    /// <summary>
    /// When the host stored a document and its answer was lost, the run stops there. The document is reported as
    /// unconfirmed and not as left, with how to find out. A new plan finds it on the host and sends only the rest.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Publish_WhoseAnswerIsLostHalfway_IsFollowedByAPlanWithoutTheStoredDocument(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = WithTwoDocumentsAndADossier();
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        places.Host.LoseAnswerOfWrite(2);

        // Act
        IndexTransfer stopped = await places.Pairing.PublishAsync(plan, s_allowed, cancellationToken);
        PublishPlan rest = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        IndexTransfer finished = await places.Pairing.PublishAsync(rest, s_allowed, cancellationToken);

        // Assert
        await Assert.That(stopped.Stopped).IsTypeOf<IndexCommitUnknownException>();
        await Assert.That(stopped.Stopped!.Message).IsEqualTo(InMemoryPlace.AnswerLost);
        await Assert.That(stopped.Steps.Select(step => (step.Name, step.Fate, step.Reason))).IsEquivalentTo(new[]
        {
            (Reports, TransferFate.Done, (string?)null),
            ("adr-0042.md", TransferFate.Unconfirmed,
                (string?)"It was sent and the answer was lost, so it may or may not be stored: compare the two places again to find out."),
            ("adr-0043.md", TransferFate.Left, (string?)PairingTexts.RunStopped),
            ("Hosted MCP", TransferFate.Left, (string?)PairingTexts.RunStopped)
        }, CollectionOrdering.Matching);
        await Assert.That(rest.WouldSend.Select(step => step.Name)).IsEquivalentTo(["adr-0043.md", "Hosted MCP"], CollectionOrdering.Matching);
        await Assert.That(finished.Steps.Where(step => step.Fate != TransferFate.Done)).IsEmpty();
        IndexSources onHost = await places.Host.SourcesAsync(PairedPlaces.Workspace, "designs", cancellationToken);
        await Assert.That((onHost.Folders.Count, onHost.Documents.Count)).IsEqualTo((1, 2));
        await Assert.That(places.Host.RevisionsOf(s_index, s_dossier)).IsEquivalentTo([s_one]);
    }

    /// <summary>
    /// An index that the host refuses to make is left with what the host said, and so is everything in it. Nothing
    /// else is asked of the host.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Publish_AnIndexThatTheHostRefuses_LeavesEverythingInIt(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces(onTheHost: false);
        places.ThisPc.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "Hosted MCP", First));
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        places.Host.RefuseWrite(1);

        // Act
        IndexTransfer transfer = await places.Pairing.PublishAsync(plan, s_allowed, cancellationToken);

        // Assert
        await Assert.That(transfer.Steps.Select(step => (step.Kind, step.Fate, step.Reason))).IsEquivalentTo(new[]
        {
            (PairedKind.Index, TransferFate.Left, (string?)InMemoryPlace.Refused),
            (PairedKind.Folder, TransferFate.Left, (string?)PairingTexts.IndexNotMadeOnTheHost),
            (PairedKind.Document, TransferFate.Left, (string?)PairingTexts.IndexNotMadeOnTheHost),
            (PairedKind.Dossier, TransferFate.Left, (string?)PairingTexts.IndexNotMadeOnTheHost)
        }, CollectionOrdering.Matching);
        await Assert.That(transfer.Stopped).IsNull();
        await Assert.That(places.Host.Writes).IsEqualTo(1);
    }

    /// <summary>
    /// A folder that the host refuses is left, and so are its documents and the dossier that names them.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Publish_AFolderThatTheHostRefuses_IsLeftWithItsDocumentsAndTheDossierThatNamesThem(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = WithTwoDocumentsAndADossier();
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        places.Host.RefuseWrite(1);

        // Act
        IndexTransfer transfer = await places.Pairing.PublishAsync(plan, s_allowed, cancellationToken);

        // Assert
        await Assert.That(transfer.Steps.Select(step => (step.Name, step.Fate, step.Reason))).IsEquivalentTo(new[]
        {
            (Reports, TransferFate.Left, (string?)InMemoryPlace.Refused),
            ("adr-0042.md", TransferFate.Left, (string?)"Its folder Reports was left."),
            ("adr-0043.md", TransferFate.Left, (string?)"Its folder Reports was left."),
            ("Hosted MCP", TransferFate.Left, (string?)"It names a source that was left: adr-0042.md, adr-0043.md.")
        }, CollectionOrdering.Matching);
        await Assert.That(transfer.Stopped).IsNull();
        await Assert.That(places.Host.Writes).IsEqualTo(1);
    }

    /// <summary>
    /// A document goes to the folder that the host has under the same name in another case. No second folder is made.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Publish_ADocumentWhoseFolderTheHostNamesInAnotherCase_UsesThatFolder(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.Host.HasFolder(s_index, "REPORTS");
        places.ThisPc.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);

        // Act
        IndexTransfer transfer = await places.Pairing.PublishAsync(plan, s_allowed, cancellationToken);

        // Assert
        await Assert.That(transfer.Steps).IsEquivalentTo([new TransferStep(PairedKind.Document, First, "adr-0042.md", TransferFate.Done) { Folder = Reports }]);
        IndexSources onHost = await places.Host.SourcesAsync(PairedPlaces.Workspace, "designs", cancellationToken);
        await Assert.That(onHost.Folders.Single().Name).IsEqualTo("REPORTS");
        await Assert.That(onHost.Documents.Single().FolderId).IsEqualTo(onHost.Folders.Single().Id);
    }

    /// <summary>
    /// A document whose folder and filename another document has on the host is left with its note, and so is the
    /// dossier that names it as a source, while the other document and the other dossier go.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Publish_ADocumentWhoseFileNameIsTakenOnTheHost_IsLeftWithTheDossierThatNamesItWhileTheRestGoes(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = WithTwoDossiersAndTheirSources();
        places.Host.HasDocument(s_index, Second, Reports, "adr-0042.md", PairedPlaces.Bytes("# Another ADR 42"));
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);

        // Act
        IndexTransfer transfer = await places.Pairing.PublishAsync(plan, s_allowed, cancellationToken);

        // Assert
        await Assert.That(transfer.Steps).IsEquivalentTo(
        [
            new TransferStep(PairedKind.Document, Third, "adr-0043.md", TransferFate.Done) { Folder = Reports },
            new TransferStep(PairedKind.Dossier, s_other.ToString("D"), "Other dossier", TransferFate.Done, null, null, s_otherRevision),
            new TransferStep(PairedKind.Document, First, "adr-0042.md", TransferFate.Left,
                "The host has another document named adr-0042.md in folder Reports, under the ID bbbbbbb2.") { Folder = Reports },
            new TransferStep(PairedKind.Dossier, s_dossier.ToString("D"), "Hosted MCP", TransferFate.Left,
                "It names a source that was left: adr-0042.md.")
        ], CollectionOrdering.Matching);
        await Assert.That(transfer.Stopped).IsNull();
        IndexSources onHost = await places.Host.SourcesAsync(PairedPlaces.Workspace, "designs", cancellationToken);
        await Assert.That(onHost.Documents.Select(document => document.Id)).IsEquivalentTo([Second, Third]);
        await Assert.That((places.Host.RevisionsOf(s_index, s_dossier).Count, places.Host.RevisionsOf(s_index, s_other).Count)).IsEqualTo((0, 1));
    }

    /// <summary>
    /// A dossier is not sent to other content: the host holds another document of the same size under the ID of a
    /// source, which a store of the host put there in an earlier run. The dossier is left, and what does not depend on
    /// that document goes.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Publish_ADossierWhoseSourceHasOtherContentOnTheHost_IsLeftWhileTheRestGoes(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = WithTwoDossiersAndTheirSources();
        places.Host.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 24"));
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);

        // Act
        IndexTransfer transfer = await places.Pairing.PublishAsync(plan, s_allowed, cancellationToken);

        // Assert
        await Assert.That(transfer.Steps).IsEquivalentTo(
        [
            new TransferStep(PairedKind.Document, Third, "adr-0043.md", TransferFate.Done) { Folder = Reports },
            new TransferStep(PairedKind.Dossier, s_other.ToString("D"), "Other dossier", TransferFate.Done, null, null, s_otherRevision),
            new TransferStep(PairedKind.Document, First, "adr-0042.md", TransferFate.Left, PairingTexts.TwoContents(8)) { Folder = Reports },
            new TransferStep(PairedKind.Dossier, s_dossier.ToString("D"), "Hosted MCP", TransferFate.Left,
                "It names a source that was left: adr-0042.md.")
        ], CollectionOrdering.Matching);
        await Assert.That((places.Host.RevisionsOf(s_index, s_dossier).Count, places.Host.RevisionsOf(s_index, s_other).Count)).IsEqualTo((0, 1));
    }

    /// <summary>
    /// A later plan compares any shared source afresh, including one created by a previous partial publish.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C28")]
    public async Task Publish_ThatStoppedAfterADocument_IsFollowedByAPlanThatReadsTheSharedSourceAgain(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = WithTwoDocumentsAndADossier();
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        places.Host.ThrottleWrite(3);
        await places.Pairing.PublishAsync(plan, s_allowed, cancellationToken);

        // Act
        PublishPlan rest = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);

        // Assert
        await Assert.That(rest.WouldSend.Select(step => step.Name)).IsEquivalentTo(["adr-0043.md", "Hosted MCP"], CollectionOrdering.Matching);
        await Assert.That(places.Host.OriginalReads).IsEqualTo(1);
    }

    /// <summary>
    /// A document that the host refuses, because its filename was taken there after the plan, is left with what the
    /// host said, and so is the dossier that names it. The refusal of one thing does not stop the run.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Publish_ADocumentThatTheHostRefuses_IsLeftWithTheDossierThatNamesItAndTheRunGoesOn(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = WithTwoDossiersAndTheirSources();
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        places.Host.HasDocument(s_index, Second, Reports, "adr-0042.md", PairedPlaces.Bytes("# Another ADR 42"));

        // Act
        IndexTransfer transfer = await places.Pairing.PublishAsync(plan, s_allowed, cancellationToken);

        // Assert
        await Assert.That(transfer.Steps).IsEquivalentTo(
        [
            new TransferStep(PairedKind.Document, First, "adr-0042.md", TransferFate.Left, "A document with that filename already exists in this folder.") { Folder = Reports },
            new TransferStep(PairedKind.Document, Third, "adr-0043.md", TransferFate.Done) { Folder = Reports },
            new TransferStep(PairedKind.Dossier, s_dossier.ToString("D"), "Hosted MCP", TransferFate.Left,
                "It names a source that was left: adr-0042.md."),
            new TransferStep(PairedKind.Dossier, s_other.ToString("D"), "Other dossier", TransferFate.Done, null, null, s_otherRevision)
        ], CollectionOrdering.Matching);
        await Assert.That(transfer.Stopped).IsNull();
        await Assert.That(transfer.FellShort).IsTrue();
        await Assert.That((places.Host.RevisionsOf(s_index, s_dossier).Count, places.Host.RevisionsOf(s_index, s_other).Count)).IsEqualTo((0, 1));
    }

    /// <summary>
    /// A dossier that got a new local revision after the plan is left: the plan names another revision than the one
    /// that would go.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Publish_ADossierThatChangedOnThisPcSinceThePlan_IsLeft(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.BothHaveRevision(PairedPlaces.Draft(s_dossier, s_one, null));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_two, s_one));
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_three, s_two));

        // Act
        IndexTransfer transfer = await places.Pairing.PublishAsync(plan, s_allowed, cancellationToken);

        // Assert
        await Assert.That(transfer.Steps).IsEquivalentTo([new TransferStep(PairedKind.Dossier, s_dossier.ToString("D"), "Hosted MCP",
            TransferFate.Left, "It changed on this PC since the comparison, so compare again.", s_one)]);
        await Assert.That(transfer.FellShort).IsTrue();
        await Assert.That(places.Host.Writes).IsEqualTo(0);
    }

    /// <summary>
    /// A dossier that got a new revision on the host after the plan is left with what the host said: the plan follows
    /// a revision that is no longer the newest there. The host keeps its own newest revision.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Publish_ADossierThatChangedOnTheHostSinceThePlan_IsLeft(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.BothHaveRevision(PairedPlaces.Draft(s_dossier, s_one, null));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_two, s_one));
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, null, false, cancellationToken);
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_three, s_one));

        // Act
        IndexTransfer transfer = await places.Pairing.PublishAsync(plan, s_allowed, cancellationToken);

        // Assert
        await Assert.That(transfer.Steps).IsEquivalentTo([new TransferStep(PairedKind.Dossier, s_dossier.ToString("D"), "Hosted MCP",
            TransferFate.Left, "The dossier changed. Reload its current revision before saving.", s_one)]);
        await Assert.That(places.Host.RevisionsOf(s_index, s_dossier)).IsEquivalentTo([s_one, s_three], CollectionOrdering.Matching);
    }

    /// <summary>
    /// The choice to publish the local version was made against one revision of the host. When the host got a newer one
    /// since the plan, the dossier is left in both places.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Publish_WithPublishMineWhenTheHostChangedSinceThePlan_LeavesBothPlacesAsTheyAre(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = ChangedInBoth();
        PublishPlan plan = await places.Pairing.PlanAsync(s_index, s_dossier, true, cancellationToken);
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_otherRevision, s_three));

        // Act
        IndexTransfer transfer = await places.Pairing.PublishAsync(plan, s_allowed, cancellationToken);

        // Assert
        await Assert.That((transfer.Steps.Single().Fate, transfer.StoredSomething, places.ThisPc.Writes)).IsEqualTo((TransferFate.Left, false, 0));
        await Assert.That(places.Host.RevisionsOf(s_index, s_dossier)).IsEquivalentTo([s_one, s_three, s_otherRevision], CollectionOrdering.Matching);
        await Assert.That(places.ThisPc.RevisionsOf(s_index, s_dossier)).IsEquivalentTo([s_one, s_two], CollectionOrdering.Matching);
    }

    // An index in both places. This PC has a folder with two documents and a dossier that names both.
    private static PairedPlaces WithTwoDocumentsAndADossier()
    {
        var places = new PairedPlaces();
        places.ThisPc.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        places.ThisPc.HasDocument(s_index, Second, Reports, "adr-0043.md", PairedPlaces.Bytes("# ADR 43"));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "Hosted MCP", First, Second));
        return places;
    }

    // An index and a folder in both places. This PC has two documents, and two dossiers that name one each.
    private static PairedPlaces WithTwoDossiersAndTheirSources()
    {
        var places = new PairedPlaces();
        places.Host.HasFolder(s_index, Reports);
        places.ThisPc.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        places.ThisPc.HasDocument(s_index, Third, Reports, "adr-0043.md", PairedPlaces.Bytes("# ADR 43"));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "Hosted MCP", First));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_other, s_otherRevision, null, "Other dossier", Third));
        return places;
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
