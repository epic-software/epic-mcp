using Epic.Index;
using Epic.Index.Pairing;
using Epic.Testing;

namespace Epic.ContractTests.Pairing;

/// <summary>
/// Verifies the comparison of an index on this PC with the index of the same workspace and short key on a host: each
/// state of a folder, a document and a dossier, both kinds of clash, an index that only one place holds, the scope of
/// one dossier, and that comparing writes nothing.
/// </summary>
/// <remarks>
/// Each test stores its case in two places in memory and compares through the pairing, so the reads of both places and
/// the questions about earlier revisions are part of what is tested.
/// </remarks>
[Property("Boundary", "Contract")]
public sealed class IndexComparisonTests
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
    /// A folder that only this PC has is only local.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    public async Task Compare_AFolderOnlyOnThisPc_IsOnlyLocal(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.ThisPc.HasFolder(s_index, Reports);

        // Act
        IndexComparison comparison = await places.Pairing.CompareAsync(s_index, null, cancellationToken);

        // Assert
        await Assert.That(PairedPlaces.Thing(comparison, PairedKind.Folder, Reports)).IsEqualTo(new PairedThing(PairedKind.Folder, Reports, Reports, PairedState.OnlyLocal));
    }

    /// <summary>
    /// A folder that only the host has is only on the host.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    public async Task Compare_AFolderOnlyOnTheHost_IsOnlyOnHost(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.Host.HasFolder(s_index, Reports);

        // Act
        IndexComparison comparison = await places.Pairing.CompareAsync(s_index, null, cancellationToken);

        // Assert
        await Assert.That(PairedPlaces.Thing(comparison, PairedKind.Folder, Reports).State).IsEqualTo(PairedState.OnlyOnHost);
    }

    /// <summary>
    /// A folder is paired by its name as the store compares names, so another case is the same folder, and it keeps the
    /// name it has on this PC.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    public async Task Compare_AFolderWithTheSameNameInAnotherCase_IsTheSame(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.ThisPc.HasFolder(s_index, Reports);
        places.Host.HasFolder(s_index, "REPORTS");

        // Act
        IndexComparison comparison = await places.Pairing.CompareAsync(s_index, null, cancellationToken);

        // Assert
        await Assert.That(comparison.Things.Where(thing => thing.Kind == PairedKind.Folder))
            .IsEquivalentTo([new PairedThing(PairedKind.Folder, Reports, Reports, PairedState.Same)]);
    }

    /// <summary>
    /// A document that only this PC has is only local, and it names its folder.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    public async Task Compare_ADocumentOnlyOnThisPc_IsOnlyLocalWithItsFolder(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.ThisPc.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));

        // Act
        IndexComparison comparison = await places.Pairing.CompareAsync(s_index, null, cancellationToken);

        // Assert
        await Assert.That(PairedPlaces.Thing(comparison, PairedKind.Document, "adr-0042.md"))
            .IsEqualTo(new PairedThing(PairedKind.Document, First, "adr-0042.md", PairedState.OnlyLocal, Folder: Reports)
            {
                Details = new(null, "", 8)
            });
    }

    /// <summary>
    /// A document that only the host has is only on the host.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    public async Task Compare_ADocumentOnlyOnTheHost_IsOnlyOnHost(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.Host.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));

        // Act
        IndexComparison comparison = await places.Pairing.CompareAsync(s_index, null, cancellationToken);

        // Assert
        await Assert.That(PairedPlaces.Thing(comparison, PairedKind.Document, "adr-0042.md"))
            .IsEqualTo(new PairedThing(PairedKind.Document, First, "adr-0042.md", PairedState.OnlyOnHost, Folder: Reports)
            {
                Details = new(null, "", 8)
            });
    }

    /// <summary>
    /// A document with the same ID and the same size in both places is the same.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    public async Task Compare_ADocumentWithTheSameIdAndSize_IsTheSame(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.BothHaveDocument(First, Reports, "adr-0042.md", "# ADR 42");

        // Act
        IndexComparison comparison = await places.Pairing.CompareAsync(s_index, null, cancellationToken);

        // Assert
        await Assert.That(PairedPlaces.Thing(comparison, PairedKind.Document, "adr-0042.md").State).IsEqualTo(PairedState.Same);
    }

    /// <summary>
    /// One document ID with two sizes is a clash, and its note gives both sizes.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    public async Task Compare_OneDocumentIdWithTwoSizes_IsAClashWithItsNote(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.ThisPc.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        places.Host.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42, as the host has it"));

        // Act
        IndexComparison comparison = await places.Pairing.CompareAsync(s_index, null, cancellationToken);

        // Assert
        PairedThing document = PairedPlaces.Thing(comparison, PairedKind.Document, "adr-0042.md");
        await Assert.That((document.State, document.Note)).IsEqualTo((PairedState.Clash,
            (string?)"This PC and the host hold different content under this document ID: 8 bytes here and 28 bytes on the host."));
    }

    /// <summary>
    /// One document ID with one size and two contents is a clash when a dossier that differs names the document,
    /// whichever place holds the newer dossier, and its note says so.
    /// </summary>
    /// <param name="dossierOnThisPc">Whether this PC has the dossier that the host does not have, and not the other way around.</param>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Compare_OneDocumentIdWithTwoContentsOfOneSize_IsAClashWhenADifferingDossierNamesIt(bool dossierOnThisPc,
        CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = WithTwoContentsOfOneSize();
        (dossierOnThisPc ? places.ThisPc : places.Host).HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "Hosted MCP", First));

        // Act
        IndexComparison comparison = await places.Pairing.CompareAsync(s_index, null, cancellationToken);

        // Assert
        PairedThing document = PairedPlaces.Thing(comparison, PairedKind.Document, "adr-0042.md");
        await Assert.That((document.State, document.Note)).IsEqualTo((PairedState.Clash,
            (string?)"This PC and the host hold different content under this document ID, of 8 bytes in both places."));
    }

    /// <summary>
    /// A document that no differing dossier names is compared by its ID and its size alone. No original is read for it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    public async Task Compare_ADocumentThatNoDifferingDossierNames_IsComparedByItsSizeAlone(CancellationToken cancellationToken)
    {
        // Arrange
        PairedPlaces places = WithTwoContentsOfOneSize();
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null));

        // Act
        IndexComparison comparison = await places.Pairing.CompareAsync(s_index, null, cancellationToken);

        // Assert
        await Assert.That(PairedPlaces.Thing(comparison, PairedKind.Document, "adr-0042.md").State).IsEqualTo(PairedState.Same);
        await Assert.That((places.ThisPc.OriginalReads, places.Host.OriginalReads)).IsEqualTo((0, 0));
    }

    /// <summary>
    /// The digest of a source is taken from a dossier of the same place when one names it. Otherwise the original is
    /// read once per comparison so a restored store never inherits the prior digest.
    /// </summary>
    /// <param name="hostHasAnEarlierRevision">Whether the host holds an earlier revision of the dossier, which names the source.</param>
    /// <param name="readsOfTheHost">How many originals three comparisons read from the host.</param>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    [Arguments(true, 0)]
    [Arguments(false, 3)]
    [EpicRequirement("REQ-C27")]
    public async Task Compare_TheContentOfASource_IsReadAgainWhenNoDossierStatesItsDigest(bool hostHasAnEarlierRevision, int readsOfTheHost,
        CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.BothHaveDocument(First, Reports, "adr-0042.md", "# ADR 42");
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "Hosted MCP", First));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_two, s_one, "Hosted MCP", First));
        if (hostHasAnEarlierRevision)
        {
            places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "Hosted MCP", First));
        }

        // Act
        IndexComparison comparison = await places.Pairing.CompareAsync(s_index, null, cancellationToken);
        await places.Pairing.CompareAsync(s_index, s_dossier, cancellationToken);
        await places.Pairing.CompareAsync(s_index, null, cancellationToken);

        // Assert
        await Assert.That(PairedPlaces.Thing(comparison, PairedKind.Document, "adr-0042.md").State).IsEqualTo(PairedState.Same);
        await Assert.That((places.ThisPc.OriginalReads, places.Host.OriginalReads)).IsEqualTo((0, readsOfTheHost));
    }

    /// <summary>
    /// A new comparison can see a different shared source after a restore even when its ID and size stay the same.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C27")]
    public async Task Compare_AHostOriginalRestoredUnderTheSameId_RechecksTheSharedSource(CancellationToken cancellationToken)
    {
        var places = new PairedPlaces();
        places.BothHaveDocument(First, Reports, "adr-0042.md", "# ADR 42");
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "Hosted MCP", First));

        IndexComparison before = await places.Pairing.CompareAsync(s_index, null, cancellationToken);
        places.Host.RestoresDocument(s_index, First, PairedPlaces.Bytes("# ADR 24"));
        IndexComparison after = await places.Pairing.CompareAsync(s_index, null, cancellationToken);

        await Assert.That(PairedPlaces.Thing(before, PairedKind.Document, "adr-0042.md").State).IsEqualTo(PairedState.Same);
        await Assert.That(PairedPlaces.Thing(after, PairedKind.Document, "adr-0042.md").State).IsEqualTo(PairedState.Clash);
    }

    /// <summary>
    /// An original that the host does not give whole has a digest that says nothing. The document is a clash with that
    /// note, and a comparison after the host gives it whole finds it the same.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    public async Task Compare_ASourceWhoseOriginalComesShort_IsAClashUntilItComesWhole(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.BothHaveDocument(First, Reports, "adr-0042.md", "# ADR 42");
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "Hosted MCP", First));
        places.Host.ServesOriginalAs(First, PairedPlaces.Bytes("# ADR"));

        // Act
        IndexComparison shortened = await places.Pairing.CompareAsync(s_index, null, cancellationToken);
        places.Host.ServesOriginalAs(First, null);
        IndexComparison whole = await places.Pairing.CompareAsync(s_index, null, cancellationToken);

        // Assert
        PairedThing document = PairedPlaces.Thing(shortened, PairedKind.Document, "adr-0042.md");
        await Assert.That((document.State, document.Note)).IsEqualTo((PairedState.Clash, (string?)PairingTexts.NotReadWhole));
        await Assert.That(PairedPlaces.Thing(whole, PairedKind.Document, "adr-0042.md").State).IsEqualTo(PairedState.Same);
    }

    /// <summary>
    /// Two documents with the same folder and filename and different IDs clash, each with a note that names the other.
    /// The folder and the filename are compared as the store compares names.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C27")]
    public async Task Compare_TwoDocumentsWithOneFolderAndFileName_ClashOnBothSides(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.ThisPc.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        places.Host.HasDocument(s_index, Second, "REPORTS", "ADR-0042.md", PairedPlaces.Bytes("# Another ADR 42"));

        // Act
        IndexComparison comparison = await places.Pairing.CompareAsync(s_index, null, cancellationToken);

        // Assert
        await Assert.That(comparison.Things.Where(thing => thing.Kind == PairedKind.Document)).IsEquivalentTo(
        [
            new PairedThing(PairedKind.Document, First, "adr-0042.md", PairedState.Clash, Folder: Reports,
                Note: "The host has another document named adr-0042.md in folder Reports, under the ID bbbbbbb2.") { ClashKey = First },
            new PairedThing(PairedKind.Document, Second, "ADR-0042.md", PairedState.Clash, Folder: "REPORTS",
                Note: "This PC has another document named ADR-0042.md in folder REPORTS, under the ID aaaaaaa1.") { ClashKey = First }
        ]);
    }

    /// <summary>
    /// Only the storage's name comparison decides which documents share a clash key.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C27")]
    public async Task Compare_UnicodeFilenames_AssignsOneKeyPerClash(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.ThisPc.HasDocument(s_index, First, Reports, "K.md", PairedPlaces.Bytes("Local K"));
        places.ThisPc.HasDocument(s_index, Second, Reports, "K.md", PairedPlaces.Bytes("Local Kelvin"));
        places.ThisPc.HasDocument(s_index, "ccccccc3", Reports, "ς.md", PairedPlaces.Bytes("Local sigma"));
        places.Host.HasDocument(s_index, "ddddddd4", Reports, "K.md", PairedPlaces.Bytes("Host K"));
        places.Host.HasDocument(s_index, "eeeeeee5", Reports, "K.md", PairedPlaces.Bytes("Host Kelvin"));
        places.Host.HasDocument(s_index, "fffffff6", Reports, "σ.md", PairedPlaces.Bytes("Host sigma"));

        // Act
        IndexComparison comparison = await places.Pairing.CompareAsync(s_index, null, cancellationToken);

        // Assert
        await Assert.That(comparison.Things.Where(thing => thing.State == PairedState.Clash)
            .Select(thing => (thing.Id, thing.ClashKey))).IsEquivalentTo(
        [
            (First, (string?)First), ("ddddddd4", First), (Second, Second), ("eeeeeee5", Second),
            ("ccccccc3", "ccccccc3"), ("fffffff6", "ccccccc3")
        ]);
    }

    /// <summary>
    /// A dossier that only this PC has is only local, with its newest revision there.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    public async Task Compare_ADossierOnlyOnThisPc_IsOnlyLocal(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null));

        // Act
        IndexComparison comparison = await places.Pairing.CompareAsync(s_index, null, cancellationToken);

        // Assert
        await Assert.That(PairedPlaces.Thing(comparison, PairedKind.Dossier, "Hosted MCP"))
            .IsEqualTo(new PairedThing(PairedKind.Dossier, s_dossier.ToString("D"), "Hosted MCP", PairedState.OnlyLocal, LocalRevision: s_one));
    }

    /// <summary>
    /// A dossier that only the host has is only on the host, with its newest revision there.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    public async Task Compare_ADossierOnlyOnTheHost_IsOnlyOnHost(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null));

        // Act
        IndexComparison comparison = await places.Pairing.CompareAsync(s_index, null, cancellationToken);

        // Assert
        await Assert.That(PairedPlaces.Thing(comparison, PairedKind.Dossier, "Hosted MCP"))
            .IsEqualTo(new PairedThing(PairedKind.Dossier, s_dossier.ToString("D"), "Hosted MCP", PairedState.OnlyOnHost, HostRevision: s_one));
    }

    /// <summary>
    /// A dossier with the same newest revision in both places is the same.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    public async Task Compare_ADossierWithTheSameNewestRevision_IsTheSame(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.BothHaveRevision(PairedPlaces.Draft(s_dossier, s_one, null));

        // Act
        IndexComparison comparison = await places.Pairing.CompareAsync(s_index, null, cancellationToken);

        // Assert
        PairedThing dossier = PairedPlaces.Thing(comparison, PairedKind.Dossier, "Hosted MCP");
        await Assert.That((dossier.State, dossier.LocalRevision, dossier.HostRevision)).IsEqualTo((PairedState.Same, (Guid?)s_one, (Guid?)s_one));
    }

    /// <summary>
    /// This PC is ahead when it holds the newest revision of the host as an earlier one and has a newer one.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    public async Task Compare_ADossierWhoseHostRevisionThisPcHolds_IsLocalAhead(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.BothHaveRevision(PairedPlaces.Draft(s_dossier, s_one, null));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_two, s_one));

        // Act
        IndexComparison comparison = await places.Pairing.CompareAsync(s_index, null, cancellationToken);

        // Assert
        PairedThing dossier = PairedPlaces.Thing(comparison, PairedKind.Dossier, "Hosted MCP");
        await Assert.That((dossier.State, dossier.LocalRevision, dossier.HostRevision)).IsEqualTo((PairedState.LocalAhead, (Guid?)s_two, (Guid?)s_one));
    }

    /// <summary>
    /// The host is ahead when it holds the newest revision of this PC as an earlier one and has a newer one.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    public async Task Compare_ADossierWhoseLocalRevisionTheHostHolds_IsHostAhead(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.BothHaveRevision(PairedPlaces.Draft(s_dossier, s_one, null));
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_two, s_one));

        // Act
        IndexComparison comparison = await places.Pairing.CompareAsync(s_index, null, cancellationToken);

        // Assert
        PairedThing dossier = PairedPlaces.Thing(comparison, PairedKind.Dossier, "Hosted MCP");
        await Assert.That((dossier.State, dossier.LocalRevision, dossier.HostRevision)).IsEqualTo((PairedState.HostAhead, (Guid?)s_one, (Guid?)s_two));
    }

    /// <summary>
    /// A dossier changed in both places when neither newest revision is a revision of the other place.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    public async Task Compare_ADossierWhereNeitherPlaceHoldsTheNewestOfTheOther_ChangedInBoth(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.BothHaveRevision(PairedPlaces.Draft(s_dossier, s_one, null));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_two, s_one));
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_three, s_one));

        // Act
        IndexComparison comparison = await places.Pairing.CompareAsync(s_index, null, cancellationToken);

        // Assert
        PairedThing dossier = PairedPlaces.Thing(comparison, PairedKind.Dossier, "Hosted MCP");
        await Assert.That((dossier.State, dossier.LocalRevision, dossier.HostRevision)).IsEqualTo((PairedState.ChangedInBoth, (Guid?)s_two, (Guid?)s_three));
    }

    /// <summary>
    /// The host also holds the local version when it took it as the person's own, under the ID that such a publish
    /// derives. The host is then ahead, whether that revision is still its newest or another one followed it.
    /// </summary>
    /// <param name="hostWentOn">Whether the host got a newer revision since.</param>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Compare_ADossierWhoseLocalVersionTheHostTookAsMine_IsHostAhead(bool hostWentOn, CancellationToken cancellationToken)
    {
        // Arrange
        Guid mine = PublishPlanner.RevisionOfMine(s_dossier, s_two);
        Guid newer = new("77777777-7777-4777-8777-777777777777");
        var places = new PairedPlaces();
        places.BothHaveRevision(PairedPlaces.Draft(s_dossier, s_one, null));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_two, s_one));
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_three, s_one));
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_two, s_one) with { RevisionId = mine, ExpectedRevisionId = s_three });
        if (hostWentOn)
        {
            places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, newer, mine));
        }

        // Act
        IndexComparison comparison = await places.Pairing.CompareAsync(s_index, null, cancellationToken);

        // Assert
        PairedThing dossier = PairedPlaces.Thing(comparison, PairedKind.Dossier, "Hosted MCP");
        await Assert.That((dossier.State, dossier.LocalRevision, dossier.HostRevision))
            .IsEqualTo((PairedState.HostAhead, (Guid?)s_two, (Guid?)(hostWentOn ? newer : mine)));
    }

    /// <summary>
    /// An index that only this PC holds is only local, and so is everything in it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    public async Task Compare_AnIndexOnlyOnThisPc_MakesEveryThingOnlyLocal(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces(onTheHost: false);
        places.ThisPc.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "Hosted MCP", First));

        // Act
        IndexComparison comparison = await places.Pairing.CompareAsync(s_index, null, cancellationToken);

        // Assert
        await Assert.That((comparison.OnThisPc, comparison.OnTheHost, comparison.WorkspaceOnThisPc, comparison.WorkspaceOnTheHost))
            .IsEqualTo((true, false, true, true));
        await Assert.That(comparison.Things.Select(thing => (thing.Kind, thing.Name, thing.State))).IsEquivalentTo(new[]
        {
            (PairedKind.Index, "Technical designs", PairedState.OnlyLocal),
            (PairedKind.Folder, Reports, PairedState.OnlyLocal),
            (PairedKind.Document, "adr-0042.md", PairedState.OnlyLocal),
            (PairedKind.Dossier, "Hosted MCP", PairedState.OnlyLocal)
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// An index that only the host holds is only on the host, and so is everything in it. The comparison also says
    /// that this PC has no workspace for a local copy.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    public async Task Compare_AnIndexOnlyOnTheHost_MakesEveryThingOnlyOnHost(CancellationToken cancellationToken)
    {
        // Arrange
        var host = new InMemoryPlace();
        host.HasWorkspace(PairedPlaces.Workspace);
        host.HasIndex(s_index);
        host.HasFolder(s_index, Reports);
        host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null));
        var sut = new IndexPairing(new InMemoryPlace(), host);

        // Act
        IndexComparison comparison = await sut.CompareAsync(s_index, null, cancellationToken);

        // Assert
        await Assert.That((comparison.OnThisPc, comparison.OnTheHost, comparison.WorkspaceOnThisPc, comparison.WorkspaceOnTheHost))
            .IsEqualTo((false, true, false, true));
        await Assert.That(comparison.Things.Select(thing => (thing.Kind, thing.Id, thing.State))).IsEquivalentTo(new[]
        {
            (PairedKind.Index, "designs", PairedState.OnlyOnHost),
            (PairedKind.Folder, Reports, PairedState.OnlyOnHost),
            (PairedKind.Dossier, s_dossier.ToString("D"), PairedState.OnlyOnHost)
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// An index that neither place holds is not found.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    public async Task Compare_NeitherPlaceHoldsTheIndex_IsNotFound(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces(onThisPc: false, onTheHost: false);

        // Act
        Func<Task> act = () => places.Pairing.CompareAsync(s_index, null, cancellationToken);

        // Assert
        IndexNotFoundException error = (await Assert.That(act).ThrowsExactly<IndexNotFoundException>())!;
        await Assert.That(error.Message).IsEqualTo("Neither this PC nor the host has an index with this key in this workspace.");
    }

    /// <summary>
    /// The things come as the index, the folders, the documents and the dossiers, each kind by name without regard to
    /// case.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    public async Task Compare_Things_ComeAsIndexFoldersDocumentsDossiersByName(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_two, null, "Beta"));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_three, s_one, null, "alpha"));
        places.ThisPc.HasDocument(s_index, Second, "Notes", "Zeta.md", PairedPlaces.Bytes("z"));
        places.Host.HasDocument(s_index, First, "archive", "alpha.md", PairedPlaces.Bytes("a"));

        // Act
        IndexComparison comparison = await places.Pairing.CompareAsync(s_index, null, cancellationToken);

        // Assert
        await Assert.That(comparison.Things.Select(thing => (thing.Kind, thing.Name))).IsEquivalentTo(new[]
        {
            (PairedKind.Index, "Technical designs"),
            (PairedKind.Folder, "archive"),
            (PairedKind.Folder, "Notes"),
            (PairedKind.Document, "alpha.md"),
            (PairedKind.Document, "Zeta.md"),
            (PairedKind.Dossier, "alpha"),
            (PairedKind.Dossier, "Beta")
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// A comparison of one dossier holds the index, that dossier, the documents its newest revision names as sources in
    /// either place, and the folders of those documents. Another dossier, another document and another folder stay out.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    public async Task Compare_OneDossier_HoldsTheDossierItsSourcesAndTheirFolders(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.BothHaveDocument(First, Reports, "adr-0042.md", "# ADR 42");
        places.ThisPc.HasDocument(s_index, Second, "Notes", "meeting.md", PairedPlaces.Bytes("# Meeting"));
        places.ThisPc.HasDocument(s_index, "ccccccc3", "Other", "other.md", PairedPlaces.Bytes("# Other"));
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "Hosted MCP", First));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_one, null, "Hosted MCP", First));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_two, s_one, "Hosted MCP", First, Second));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_three, s_three, null, "Another dossier", "ccccccc3"));

        // Act
        IndexComparison comparison = await places.Pairing.CompareAsync(s_index, s_dossier, cancellationToken);

        // Assert
        await Assert.That(comparison.DossierId).IsEqualTo(s_dossier);
        await Assert.That(comparison.Things.Select(thing => (thing.Kind, thing.Name, thing.State))).IsEquivalentTo(new[]
        {
            (PairedKind.Index, "Technical designs", PairedState.Same),
            (PairedKind.Folder, "Notes", PairedState.OnlyLocal),
            (PairedKind.Folder, Reports, PairedState.Same),
            (PairedKind.Document, "adr-0042.md", PairedState.Same),
            (PairedKind.Document, "meeting.md", PairedState.OnlyLocal),
            (PairedKind.Dossier, "Hosted MCP", PairedState.LocalAhead)
        }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// A comparison of one dossier that neither place holds is not found.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    public async Task Compare_OneDossierThatNeitherPlaceHolds_IsNotFound(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();

        // Act
        Func<Task> act = () => places.Pairing.CompareAsync(s_index, s_dossier, cancellationToken);

        // Assert
        IndexNotFoundException error = (await Assert.That(act).ThrowsExactly<IndexNotFoundException>())!;
        await Assert.That(error.Message).IsEqualTo("Neither this PC nor the host has this dossier in the index.");
    }

    /// <summary>
    /// A comparison changes nothing on this PC and nothing on the host, also when it has to ask both places for
    /// earlier revisions.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    public async Task Compare_WithDifferencesOfEveryKind_WritesNothingInEitherPlace(CancellationToken cancellationToken)
    {
        // Arrange
        var places = new PairedPlaces();
        places.ThisPc.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        places.Host.HasDocument(s_index, Second, "Host only", "host.md", PairedPlaces.Bytes("# Host"));
        places.BothHaveRevision(PairedPlaces.Draft(s_dossier, s_one, null));
        places.ThisPc.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_two, s_one));
        places.Host.HasRevision(s_index, PairedPlaces.Draft(s_dossier, s_three, s_one));

        // Act
        await places.Pairing.CompareAsync(s_index, null, cancellationToken);
        await places.Pairing.CompareAsync(s_index, s_dossier, cancellationToken);

        // Assert
        await Assert.That((places.ThisPc.Writes, places.Host.Writes)).IsEqualTo((0, 0));
    }

    // One document ID in both places with eight bytes in each, which are not the same bytes.
    private static PairedPlaces WithTwoContentsOfOneSize()
    {
        var places = new PairedPlaces();
        places.ThisPc.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 42"));
        places.Host.HasDocument(s_index, First, Reports, "adr-0042.md", PairedPlaces.Bytes("# ADR 24"));
        return places;
    }
}
