using Epic.Index.Pairing;
using Epic.Modules.Index.Publishing;
using Epic.Testing;

namespace Epic.ContractTests.IndexPublishing;

/// <summary>
/// Verifies the question that the person answers before a publish sends anything.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class PublishQuestionTests
{
    /// <summary>
    /// The question counts what would be sent, names it, says what would not be sent and who reads the rest.
    /// </summary>
    [Test]
    public async Task Of_APlan_HoldsTheCountsAndTheNamesAndWhoReadsIt()
    {
        // Arrange
        PublishPlan plan = TransferSamples.Plan();

        // Act
        string actual = PublishQuestion.Of(plan);

        // Assert
        await Assert.That(actual).IsEqualTo(
            "Publish 1 folder, 1 document and 1 dossier from the index \"Architecture\" (arch) to the host? Folder: Decisions. " +
            "Document: adr-0042.md. Dossier: Payment architecture. Not sent: 1 document. Everyone who signs in to the host can read what is sent.");
    }

    /// <summary>
    /// A title and description of a document left behind do not appear in the consent for a folder that goes.
    /// </summary>
    [Test]
    [EpicRequirement("REQ-C27")]
    public async Task Of_APlanThatLeavesADescribedDocument_DoesNotDiscloseItsMetadataAsSent()
    {
        PublishPlan plan = TransferSamples.Plan([TransferSamples.OfFolder()], [TransferSamples.LeftDocument]);
        var document = new PairedThing(PairedKind.Document, TransferSamples.OtherDocument, "adr-0043.md", PairedState.OnlyLocal)
        {
            Details = new("A title", "A description.", 8),
            IsTooLargeForTheHost = true
        };
        plan = plan with { Comparison = plan.Comparison with { Things = [.. plan.Comparison.Things, document] } };

        string actual = PublishQuestion.Of(plan);

        await Assert.That(actual).DoesNotContain(PublishQuestion.Along);
    }

    /// <summary>
    /// The same choice can send a new, newer or divergent dossier. Only the last needs a conflict warning.
    /// </summary>
    [Test]
    [Arguments(PairedState.OnlyLocal, false)]
    [Arguments(PairedState.LocalAhead, false)]
    [Arguments(PairedState.ChangedInBoth, true)]
    [EpicRequirement("REQ-C27")]
    public async Task Of_APlanThatPublishesMine_WarnsOnlyAboutAnOutgoingConflict(PairedState state, bool warning)
    {
        // Arrange
        PublishPlan plan = TransferSamples.Plan([TransferSamples.OfDossier()], [], dossierId: TransferSamples.Dossier, publishMine: true);
        PairedThing dossier = plan.Comparison.Things.Single(thing => thing.Kind == PairedKind.Dossier);
        plan = plan with
        {
            Comparison = plan.Comparison with
            {
                Things = [dossier with { State = state, HostRevision = state == PairedState.OnlyLocal ? null : dossier.HostRevision }]
            }
        };

        // Act
        string actual = PublishQuestion.Of(plan);

        // Assert
        const string Warning = "The local version of a dossier that changed in both places becomes its newest revision on the host.";
        await Assert.That(actual.Contains(Warning, StringComparison.Ordinal)).IsEqualTo(warning);
        await Assert.That(actual).DoesNotContain("Not sent");
    }

    /// <summary>
    /// The same plan gives the same text, because a client that answers with a second call must be asked the same question.
    /// </summary>
    [Test]
    public async Task Of_TheSamePlanComputedTwice_IsTheSameText()
    {
        // Act
        string first = PublishQuestion.Of(TransferSamples.Plan());
        string second = PublishQuestion.Of(TransferSamples.Plan());

        // Assert
        await Assert.That(second).IsEqualTo(first);
    }

    /// <summary>
    /// Two documents with one filename and two dossiers with one title are told apart, and other names stay as they are.
    /// </summary>
    [Test]
    public async Task Of_ThingsThatShareAName_TellsThemApart()
    {
        // Arrange
        TransferStep other = TransferSamples.OfDossier() with { Id = "75000000-0000-0000-0000-000000000005" };
        PublishPlan plan = TransferSamples.Plan(
        [
            TransferSamples.OfDocument(), TransferSamples.OfDocument(id: TransferSamples.OtherDocument) with { Name = "ADR-0042.md", Folder = "Drafts" },
            TransferSamples.OfDocument(id: "c9d0e1f2") with { Name = "notes.md" }, TransferSamples.OfDossier(), other
        ]);

        // Act
        string actual = PublishQuestion.Of(plan);

        // Assert
        await Assert.That(actual).Contains("Documents: adr-0042.md (Decisions), ADR-0042.md (Drafts), notes.md.");
        await Assert.That(actual).Contains($"Dossiers: Payment architecture ({TransferSamples.Dossier}), Payment architecture ({other.Id}).");
    }

    /// <summary>
    /// The length is bounded whatever the index holds: a few names are spelled out and the rest is counted.
    /// </summary>
    [Test]
    public async Task Of_ALargeIndexWithLongNames_StaysBoundedAndCountsTheRest()
    {
        // Arrange
        string name = new('n', 300);
        PublishPlan plan = TransferSamples.Plan(
        [
            .. Enum.GetValues<PairedKind>().SelectMany(kind => Enumerable.Range(0, 1000)
                .Select(number => new TransferStep(kind, TransferSamples.Dossier.ToString("D"), $"{number} {name}", TransferFate.Done)))
        ]);

        // Act
        string actual = PublishQuestion.Of(plan);

        // Assert
        await Assert.That(actual).Contains("1000 documents and 1000 dossiers");
        await Assert.That(actual).Contains("and 995 more");
        await Assert.That(actual.Length).IsLessThan(2000);
    }

    /// <summary>
    /// A name is text that somebody else may have written. It cannot break the line of the question, hide text in it
    /// or turn its reading order around, and it is not cut in the middle of a character.
    /// </summary>
    /// <param name="name">The name as it is stored.</param>
    /// <param name="shown">The name as the question shows it.</param>
    [Test]
    [Arguments("a\r\n\tb", "a b")]
    [Arguments("  a  ", "a")]
    [Arguments("a\u202Eb\u200Bc", "abc")]
    [Arguments("a\u0000b", "a b")]
    public async Task OneLine_ANameWithCharactersThatDoNotShow_LeavesOneReadableLine(string name, string shown)
    {
        // Act
        string actual = TransferWords.OneLine(name);

        // Assert
        await Assert.That(actual).IsEqualTo(shown);
    }

    /// <summary>
    /// A long name is cut at the bound, and one character earlier when the bound would split a character in two.
    /// </summary>
    [Test]
    public async Task OneLine_ALongName_IsCutBetweenTwoCharacters()
    {
        // Arrange
        string start = new('n', TransferWords.MaxNameLength - 1);

        // Act
        string plain = TransferWords.OneLine(start + "nnnn");
        string split = TransferWords.OneLine(start + char.ConvertFromUtf32(0x1F4C4) + "nnnn");

        // Assert
        await Assert.That(plain).IsEqualTo(start + "n...");
        await Assert.That(split).IsEqualTo(start + "...");
    }
}
