using Epic.Index;
using Epic.Index.Domain;
using Epic.Testing;

namespace Epic.UnitTests;

/// <summary>
/// Pins the rules of a dossier save that <see cref="DossierSaveRules"/> applies to what a storage retains: replay and
/// reuse of a revision identity, the current head, the attached sources, immutable statement revisions and page pins.
/// </summary>
public sealed class IndexDossierSaveRuleTests
{
    private static readonly Guid DossierId = new("50000000-0000-0000-0000-000000000005");
    private static readonly Guid OtherDossierId = new("51000000-0000-0000-0000-000000000051");
    private static readonly Guid HeadRevisionId = new("60000000-0000-0000-0000-000000000006");
    private static readonly Guid OlderRevisionId = new("61000000-0000-0000-0000-000000000061");
    private static readonly Guid StatementId = new("70000000-0000-0000-0000-000000000007");
    private static readonly Guid StatementRevisionId = new("71000000-0000-0000-0000-000000000071");
    private static readonly Guid NewStatementRevisionId = new("72000000-0000-0000-0000-000000000072");
    private static readonly Guid PageId = new("80000000-0000-0000-0000-000000000008");
    private static readonly Guid PageRevisionId = new("81000000-0000-0000-0000-000000000081");
    private static readonly DateTimeOffset RetrievedAt = new(2026, 11, 2, 9, 30, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset CreatedAt = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    [Arguments(null, false, "hash-b", DossierReplay.New)]
    [Arguments(null, true, "hash-b", DossierReplay.Conflict)]
    [Arguments("hash-b", false, "hash-b", DossierReplay.Repeat)]
    [Arguments("hash-b", true, "hash-b", DossierReplay.Repeat)]
    [Arguments("hash-a", true, "hash-b", DossierReplay.Conflict)]
    [Arguments("HASH-B", true, "hash-b", DossierReplay.Conflict)]
    public async Task Replay_RetainedHashAndIdentityUse_TellsTheRequestApart(string? retainedHash, bool identityUsed, string requestHash,
        DossierReplay expected)
    {
        // Arrange

        // Act
        DossierReplay replay = DossierSaveRules.Replay(retainedHash, identityUsed, requestHash);

        // Assert
        await Assert.That(replay).IsEqualTo(expected);
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    [Arguments("legacy-hash", DossierReplay.Repeat)]
    [Arguments("another-legacy-hash", DossierReplay.Conflict)]
    public async Task Replay_RetainedHashOfAnOlderLayout_IsARepeatOnlyWhenItMatchesTheRequest(string retainedHash, DossierReplay expected)
    {
        // Arrange
        static bool MatchesLegacy(string retained) => retained == "legacy-hash";

        // Act
        DossierReplay replay = DossierSaveRules.Replay(retainedHash, identityUsed: true, "hash-b", MatchesLegacy);

        // Assert
        await Assert.That(replay).IsEqualTo(expected);
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    [Arguments(false)]
    [Arguments(true)]
    public async Task RequireFits_AttachingToAHistoricalDraft_BoundsRepeatedStatementsBeforeRendering(bool onSubpage)
    {
        var statement = new DossierStatementDraft(StatementId, StatementRevisionId, new string('x', DossierPage.MaximumPlacedText / 2 + 1), []);
        var page = new DossierPageDraft(PageId, "Page", "Body", [new(StatementRevisionId, 0), new(StatementRevisionId, 4)]);
        var draft = new DossierDraft(DossierId, HeadRevisionId, OlderRevisionId, "Review", "", "Updated summary",
            onSubpage ? new DossierPageDraft(Guid.NewGuid(), "Main", "Overview") : page,
            onSubpage ? [new(page)] : [], ["evidence"], [statement]);

        Action act = () => DossierAnswerBounds.RequireFits(draft, [new("evidence", "evidence.md", 8, "digest")], default);

        IndexRuleException error = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That(error.Member).IsEqualTo("statements");
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task RequireHead_NewDossierWhoseIdentityIsFree_Passes()
    {
        // Arrange

        // Act
        Action act = () => DossierSaveRules.RequireHead(DossierId, null, null, usedElsewhere: false);

        // Assert
        await Assert.That(act).ThrowsNothing();
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task RequireHead_DraftOfTheCurrentRevision_Passes()
    {
        // Arrange

        // Act
        Action act = () => DossierSaveRules.RequireHead(DossierId, HeadRevisionId, HeadRevisionId, usedElsewhere: false);

        // Assert
        await Assert.That(act).ThrowsNothing();
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task RequireHead_DraftOfAnOlderRevision_ThrowsConflictThatTheDossierChanged()
    {
        // Arrange

        // Act
        Action act = () => DossierSaveRules.RequireHead(DossierId, OlderRevisionId, HeadRevisionId, usedElsewhere: false);

        // Assert
        IndexConflictException conflict = (await Assert.That(act).ThrowsExactly<IndexConflictException>())!;
        await Assert.That(conflict.Message).IsEqualTo("The dossier changed. Reload its current revision before saving.");
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task RequireHead_NewDossierOverOneTheIndexHolds_ThrowsConflictThatTheDossierChanged()
    {
        // Arrange

        // Act
        Action act = () => DossierSaveRules.RequireHead(DossierId, null, HeadRevisionId, usedElsewhere: false);

        // Assert
        IndexConflictException conflict = (await Assert.That(act).ThrowsExactly<IndexConflictException>())!;
        await Assert.That(conflict.Message).IsEqualTo("The dossier changed. Reload its current revision before saving.");
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task RequireHead_DraftOfADossierThatNoIndexHolds_ThrowsNotFoundInThisStorage()
    {
        // Arrange

        // Act
        Action act = () => DossierSaveRules.RequireHead(DossierId, OlderRevisionId, null, usedElsewhere: false);

        // Assert
        IndexNotFoundException missing = (await Assert.That(act).ThrowsExactly<IndexNotFoundException>())!;
        await Assert.That(missing.Message).IsEqualTo(
            $"This storage has no dossier with the ID {DossierId} in this workspace. Save the draft to the storage it was read from, " +
            "or leave out expectedRevisionId to make the dossier here.");
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task RequireHead_DraftOfADossierInAnotherIndex_ThrowsNotFoundInAnotherIndex()
    {
        // Arrange

        // Act
        Action act = () => DossierSaveRules.RequireHead(DossierId, OlderRevisionId, null, usedElsewhere: true);

        // Assert
        IndexNotFoundException missing = (await Assert.That(act).ThrowsExactly<IndexNotFoundException>())!;
        await Assert.That(missing.Message).IsEqualTo(InAnotherIndex());
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task RequireHead_NewDossierUnderTheIdentityOfOneInAnotherIndex_ThrowsRuleInAnotherIndex()
    {
        // Arrange

        // Act
        Action act = () => DossierSaveRules.RequireHead(DossierId, null, null, usedElsewhere: true);

        // Assert
        IndexRuleException refusal = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That(refusal.Message).IsEqualTo(InAnotherIndex());
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task RequireSources_EverySourceRetained_Passes()
    {
        // Arrange
        string[] sourceIds = ["doc-1", "doc-2"];
        DossierSource[] retained = [Source("doc-2"), Source("doc-1")];

        // Act
        Action act = () => DossierSaveRules.RequireSources(sourceIds, retained);

        // Assert
        await Assert.That(act).ThrowsNothing();
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task RequireSources_SourcesMissing_ThrowsRuleNamingThemInTheOrderOfTheDraft()
    {
        // Arrange
        string[] sourceIds = ["doc-3", "doc-1", "doc-2"];
        DossierSource[] retained = [Source("doc-1")];

        // Act
        Action act = () => DossierSaveRules.RequireSources(sourceIds, retained);

        // Assert
        IndexRuleException refusal = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That(refusal.Message).IsEqualTo(
            "This index has no document doc-3, doc-2. The sourceIds of a dossier name documents of its own index.");
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task RequireSources_MoreSourcesMissingThanARefusalNames_ThrowsRuleNamingTheFirstMaximumNamed()
    {
        // Arrange
        string[] sourceIds = ["doc-1", "doc-2", "doc-3", "doc-4", "doc-5", "doc-6", "doc-7", "doc-8", "doc-9"];

        // Act
        Action act = () => DossierSaveRules.RequireSources(sourceIds, []);

        // Assert
        IndexRuleException refusal = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That(refusal.Message).IsEqualTo("This index has no document doc-1, doc-2, doc-3, doc-4, doc-5, doc-6, doc-7, doc-8. " +
            "The sourceIds of a dossier name documents of its own index.");
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task NewStatements_RetainedRevisionWithTheSameContentAndANewOne_KeepsOnlyTheNewOne()
    {
        // Arrange
        StatementRevision pinned = Statement(StatementRevisionId, "The pump runs.", "40 litres a minute");
        StatementRevision added = Statement(NewStatementRevisionId, "The pump is quiet.", "under 50 decibels");
        var retained = new Dictionary<Guid, RetainedStatement>
        {
            [StatementRevisionId] = new(StatementId, "The pump runs.", () => [Draft("40 litres a minute")])
        };

        // Act
        IReadOnlyList<StatementRevision> kept = DossierSaveRules.NewStatements([pinned, added], retained);

        // Assert
        await Assert.That(kept).IsEquivalentTo(new[] { added }, CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    [Arguments("90000000-0000-0000-0000-000000000009", "The pump runs.", "40 litres a minute")]
    [Arguments("70000000-0000-0000-0000-000000000007", "The pump runs fast.", "40 litres a minute")]
    [Arguments("70000000-0000-0000-0000-000000000007", "The pump runs.", "41 litres a minute")]
    public async Task NewStatements_RetainedRevisionWithOtherStatementContentOrSources_ThrowsConflictThatItCannotChange(
        string statementId, string markdown, string passage)
    {
        // Arrange
        var retained = new Dictionary<Guid, RetainedStatement>
        {
            [StatementRevisionId] = new(StatementId, "The pump runs.", () => [Draft("40 litres a minute")])
        };
        var changed = new StatementRevision(DossierId, Guid.Parse(statementId), markdown, [Reference(passage)], CreatedAt, StatementRevisionId);

        // Act
        Func<IReadOnlyList<StatementRevision>> act = () => DossierSaveRules.NewStatements([changed], retained);

        // Assert
        IndexConflictException conflict = (await Assert.That(act).ThrowsExactly<IndexConflictException>())!;
        await Assert.That(conflict.Message).IsEqualTo("A pinned statement revision cannot be changed. Supply a new revision ID.");
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task Pin_PageThatNoDossierHas_IsANewPage()
    {
        // Arrange
        var page = new DossierPage(PageId, "Overview", "The pump was checked.");

        // Act
        DossierPagePin pin = DossierSaveRules.Pin(page, DossierId, ownerDossierId: null, unchangedRevisionId: null);

        // Assert
        await Assert.That(pin).IsEqualTo(new DossierPagePin(page, IsNewPage: true, RetainedRevisionId: null));
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task Pin_UnchangedPageOfTheDossier_PinsItsRetainedRevision()
    {
        // Arrange
        var page = new DossierPage(PageId, "Overview", "The pump was checked.");

        // Act
        DossierPagePin pin = DossierSaveRules.Pin(page, DossierId, DossierId, PageRevisionId);

        // Assert
        await Assert.That(pin).IsEqualTo(new DossierPagePin(page, IsNewPage: false, PageRevisionId));
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task Pin_ChangedPageOfTheDossier_KeepsANewRevision()
    {
        // Arrange
        var page = new DossierPage(PageId, "Overview", "The pump was checked.");

        // Act
        DossierPagePin pin = DossierSaveRules.Pin(page, DossierId, DossierId, unchangedRevisionId: null);

        // Assert
        await Assert.That(pin).IsEqualTo(new DossierPagePin(page, IsNewPage: false, RetainedRevisionId: null));
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task Pin_PageOfAnotherDossier_ThrowsRuleToChoosePagesInThisDossier()
    {
        // Arrange
        var page = new DossierPage(PageId, "Overview", "The pump was checked.");

        // Act
        Func<DossierPagePin> act = () => DossierSaveRules.Pin(page, DossierId, OtherDossierId, PageRevisionId);

        // Assert
        IndexRuleException refusal = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That(refusal.Message).IsEqualTo("Choose pages in this dossier.");
    }

    private static string InAnotherIndex() =>
        $"The dossier {DossierId} is in another index of this workspace. Save the draft to that index, or give it a new dossierId " +
        "and leave out expectedRevisionId to make a dossier here.";

    private static DossierSource Source(string id) => new(id, id + ".md", 14, "92969CCDE309B909E76073DD211B0EFEF81CEA936C2E8B45B417C8ED57BF0214");

    private static SourceReference Reference(string passage) =>
        new("Field notes", "notes.md#flow", passage, RetrievedAt, documentId: new DocumentId("7k3m9q2d"));

    private static SourceReferenceDraft Draft(string passage) => SourceReferenceDraft.FromDomain(Reference(passage));

    private static StatementRevision Statement(Guid revisionId, string markdown, string passage) =>
        new(DossierId, StatementId, markdown, [Reference(passage)], CreatedAt, revisionId);
}
