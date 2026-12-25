using Epic.Index;
using Epic.Index.Domain;
using Epic.Testing;
using Microsoft.Extensions.Time.Testing;

namespace Epic.UnitTests;

/// <summary>
/// Pins how <see cref="IndexDossiers.SaveDossierAsync"/> applies the save rules over the ports of the storage: a
/// repeat is answered from one read, and a reused identity, a stale head or a missing index or dossier is refused
/// before anything is written. The write decides again, so a revision that another writer saved between the read and
/// the write is answered there, and nothing is staged over a head that moved.
/// </summary>
public sealed class IndexDossierSaveTests
{
    private const string ShortKey = "research";
    private static readonly Guid WorkspaceId = new("10000000-0000-0000-0000-000000000001");
    private static readonly Guid DossierId = new("50000000-0000-0000-0000-000000000005");
    private static readonly Guid OtherDossierId = new("51000000-0000-0000-0000-000000000051");
    private static readonly Guid RevisionId = new("60000000-0000-0000-0000-000000000006");
    private static readonly Guid HeadRevisionId = new("61000000-0000-0000-0000-000000000061");
    private static readonly Guid OlderRevisionId = new("62000000-0000-0000-0000-000000000062");
    private static readonly Guid MainPageId = new("80000000-0000-0000-0000-000000000008");
    private static readonly Guid StatementId = new("70000000-0000-0000-0000-000000000007");
    private static readonly Guid StatementRevisionId = new("71000000-0000-0000-0000-000000000071");
    private static readonly DateTimeOffset SavedAt = new(2026, 12, 1, 8, 0, 0, TimeSpan.Zero);

    private readonly IndexMemoryStorage _storage = new();

    private IndexDossiers Sut => new(_storage, _storage, new FakeTimeProvider(SavedAt));

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task SaveDossierAsync_NewDossier_StagesOneRevisionInOneWrite()
    {
        // Arrange
        WithIndex();

        // Act
        DossierEntry entry = await Sut.SaveDossierAsync(WorkspaceId, ShortKey, Draft(expectedRevisionId: null), CancellationToken.None);

        // Assert
        await Assert.That(entry).IsEqualTo(new DossierEntry(DossierId, RevisionId, "Pump review", "Field notes"));
        await Assert.That(_storage.Calls).IsEquivalentTo(new[] { "ReadAsync", "WriteAsync", "Dossiers.Add", "Commit" }, CollectionOrdering.Matching);
        await Assert.That((_storage.AddedPlans.Single().Head, _storage.AddedPlans.Single().Sequence)).IsEqualTo(((ISavedDossier?)null, 1));
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task SaveDossierAsync_IdenticalReplay_AnswersTheSavedEntryWithoutAWrite()
    {
        // Arrange
        WithIndex();
        DossierEntry saved = await Sut.SaveDossierAsync(WorkspaceId, ShortKey, Draft(expectedRevisionId: null), CancellationToken.None);
        _storage.Calls.Clear();

        // Act
        DossierEntry entry = await Sut.SaveDossierAsync(WorkspaceId, ShortKey, Draft(expectedRevisionId: null), CancellationToken.None);

        // Assert
        await Assert.That(entry).IsEqualTo(saved);
        await Assert.That(_storage.Calls).IsEquivalentTo(new[] { "ReadAsync" }, CollectionOrdering.Matching);
        await Assert.That(_storage.AddedPlans).HasSingleItem();
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task SaveDossierAsync_RevisionIdOfTheDossierSavedForAnotherDraft_ThrowsConflictWithoutAWrite()
    {
        // Arrange
        WithIndex();
        _storage.AddRevision(ShortKey, new(DossierId, RevisionId, "Pump review", "Field notes"), 1, "the hash of another draft");

        // Act
        Func<Task> act = () => Sut.SaveDossierAsync(WorkspaceId, ShortKey, Draft(expectedRevisionId: null), CancellationToken.None);

        // Assert
        IndexConflictException conflict = (await Assert.That(act).ThrowsExactly<IndexConflictException>())!;
        await Assert.That(conflict.Message).IsEqualTo("This dossier revision ID was already used for a different draft.");
        await Assert.That(_storage.Calls).IsEquivalentTo(new[] { "ReadAsync" }, CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task SaveDossierAsync_RevisionIdUsedByAnotherDossier_ThrowsConflictWithoutAWrite()
    {
        // Arrange
        WithIndex();
        _storage.AddRevision(ShortKey, new(OtherDossierId, RevisionId, "Valve review", ""), 1, "the hash of another draft");

        // Act
        Func<Task> act = () => Sut.SaveDossierAsync(WorkspaceId, ShortKey, Draft(expectedRevisionId: null), CancellationToken.None);

        // Assert
        IndexConflictException conflict = (await Assert.That(act).ThrowsExactly<IndexConflictException>())!;
        await Assert.That(conflict.Message).IsEqualTo("This dossier revision ID was already used for a different draft.");
        await Assert.That(_storage.Calls).IsEquivalentTo(new[] { "ReadAsync" }, CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task SaveDossierAsync_DraftOfAnOlderRevision_ThrowsConflictThatTheDossierChangedWithoutAWrite()
    {
        // Arrange
        WithIndex();
        _storage.AddRevision(ShortKey, new(DossierId, OlderRevisionId, "Pump review", "Field notes"), 1, "the hash of the first draft");
        _storage.AddRevision(ShortKey, new(DossierId, HeadRevisionId, "Pump review", "Field notes"), 2, "the hash of the second draft");

        // Act
        Func<Task> act = () => Sut.SaveDossierAsync(WorkspaceId, ShortKey, Draft(OlderRevisionId), CancellationToken.None);

        // Assert
        IndexConflictException conflict = (await Assert.That(act).ThrowsExactly<IndexConflictException>())!;
        await Assert.That(conflict.Message).IsEqualTo("The dossier changed. Reload its current revision before saving.");
        await Assert.That(_storage.Calls).IsEquivalentTo(new[] { "ReadAsync" }, CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task SaveDossierAsync_IndexMissing_ThrowsNotFoundWithoutAWrite()
    {
        // Arrange

        // Act
        Func<Task> act = () => Sut.SaveDossierAsync(WorkspaceId, ShortKey, Draft(expectedRevisionId: null), CancellationToken.None);

        // Assert
        IndexNotFoundException missing = (await Assert.That(act).ThrowsExactly<IndexNotFoundException>())!;
        await Assert.That(missing.Message).IsEqualTo(IndexFailures.IndexUnavailable);
        await Assert.That(_storage.Calls).IsEquivalentTo(new[] { "ReadAsync" }, CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task SaveDossierAsync_DraftOfADossierTheIndexDoesNotHold_ThrowsNotFoundWithoutAWrite()
    {
        // Arrange
        WithIndex();

        // Act
        Func<Task> act = () => Sut.SaveDossierAsync(WorkspaceId, ShortKey, Draft(HeadRevisionId), CancellationToken.None);

        // Assert
        IndexNotFoundException missing = (await Assert.That(act).ThrowsExactly<IndexNotFoundException>())!;
        await Assert.That(missing.Message).IsEqualTo(
            $"This storage has no dossier with the ID {DossierId} in this workspace. Save the draft to the storage it was read from, " +
            "or leave out expectedRevisionId to make the dossier here.");
        await Assert.That(_storage.Calls).IsEquivalentTo(new[] { "ReadAsync" }, CollectionOrdering.Matching);
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task SaveDossierAsync_IdenticalRevisionSavedBetweenTheReadAndTheWrite_AnswersTheSavedEntryWithoutStagingOrCommitting()
    {
        // Arrange
        WithIndex();
        string requestHash = await RequestHashOfAsync(Draft(expectedRevisionId: null));
        var saved = new DossierEntry(DossierId, RevisionId, "Pump review", "Field notes");
        _storage.BeforeNextWrite = () => _storage.AddRevision(ShortKey, saved, 1, requestHash);

        // Act
        DossierEntry entry = await Sut.SaveDossierAsync(WorkspaceId, ShortKey, Draft(expectedRevisionId: null), CancellationToken.None);

        // Assert
        await Assert.That(entry).IsEqualTo(saved);
        await Assert.That(_storage.Calls).IsEquivalentTo(new[] { "ReadAsync", "WriteAsync" }, CollectionOrdering.Matching);
        await Assert.That(_storage.AddedPlans).IsEmpty();
    }

    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task SaveDossierAsync_HeadMovedBetweenTheReadAndTheWrite_ThrowsConflictThatTheDossierChangedWithoutStagingOrCommitting()
    {
        // Arrange
        WithIndex();
        _storage.BeforeNextWrite = () =>
            _storage.AddRevision(ShortKey, new(DossierId, HeadRevisionId, "Pump review", "Field notes"), 1, "the hash of another draft");

        // Act
        Func<Task> act = () => Sut.SaveDossierAsync(WorkspaceId, ShortKey, Draft(expectedRevisionId: null), CancellationToken.None);

        // Assert
        IndexConflictException conflict = (await Assert.That(act).ThrowsExactly<IndexConflictException>())!;
        await Assert.That(conflict.Message).IsEqualTo("The dossier changed. Reload its current revision before saving.");
        await Assert.That(_storage.Calls).IsEquivalentTo(new[] { "ReadAsync", "WriteAsync" }, CollectionOrdering.Matching);
        await Assert.That(_storage.AddedPlans).IsEmpty();
    }

    /// <summary>
    /// The largest composition that a save takes is saved. One subpage or one citation more is refused in a sentence that
    /// names the bound, and nothing is written. The storage throws when a save reads the bytes of a document.
    /// </summary>
    [Test]
    [EpicRequirement("index-dossier-revisions")]
    [Arguments(1_000, 0, null)]
    [Arguments(0, 20_000, null)]
    [Arguments(1_001, 0, "A dossier may have at most 1000 subpages, and this draft has 1001. Split it into smaller dossiers.")]
    [Arguments(0, 20_001, "The statements of a dossier may list at most 20000 sources together, and this draft lists 20001. Split it into smaller dossiers.")]
    public async Task SaveDossierAsync_AtAndOverTheBoundsOfARevision_SavesOrRefusesWithoutAWrite(int subpages, int citations, string? refusal)
    {
        // Arrange
        WithIndex();

        // Act
        Func<Task> act = () => Sut.SaveDossierAsync(WorkspaceId, ShortKey, Draft(subpages, citations), CancellationToken.None);

        // Assert
        if (refusal is null)
        {
            await Assert.That(act).ThrowsNothing();
            await Assert.That(_storage.AddedPlans).HasSingleItem();
            return;
        }

        IndexRuleException rule = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That(rule.Message).IsEqualTo(refusal);
        await Assert.That(_storage.Calls).IsEquivalentTo(new[] { "ReadAsync" }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// A draft too large to read back is refused for its size before the quoted document is read: the storage throws
    /// when a save reads the bytes of a document.
    /// </summary>
    [Test]
    [EpicRequirement("index-dossier-revisions")]
    public async Task SaveDossierAsync_DraftTooLargeToReadBack_IsRefusedBeforeTheQuotedDocumentIsRead()
    {
        // Arrange
        const string DocumentId = "7k3m9q2d";
        WithIndex();
        _storage.AddDocument(ShortKey, new(new(DocumentId, Guid.NewGuid(), "Notes", "", 12, "Notes.md"), "the digest of the notes"));
        DossierDraft draft = Draft(subpages: 0, citations: 0);
        draft = draft with
        {
            SourceIds = [DocumentId],
            MainPage = draft.MainPage with { Embeds = [new(StatementRevisionId, 0)] },
            Statements = [new(StatementId, StatementRevisionId, "The pump holds.",
                [new("Notes", "Notes.md", new string('a', 11 * 1024 * 1024), SavedAt, DocumentId: DocumentId)])]
        };

        // Act
        Func<Task> act = () => Sut.SaveDossierAsync(WorkspaceId, ShortKey, draft, CancellationToken.None);

        // Assert
        IndexRuleException rule = (await Assert.That(act).ThrowsExactly<IndexRuleException>())!;
        await Assert.That(rule.Message).StartsWith("The saved dossier would be too large to read.");
        await Assert.That(_storage.Calls).IsEquivalentTo(new[] { "ReadAsync" }, CollectionOrdering.Matching);
    }

    // The hash under which a storage of its own saves the draft: what another writer that saved the same revision retained.
    private static async Task<string> RequestHashOfAsync(DossierDraft draft)
    {
        var elsewhere = new IndexMemoryStorage();
        elsewhere.AddIndex(new(WorkspaceId, ShortKey, "Research", ""));
        await new IndexDossiers(elsewhere, elsewhere, new FakeTimeProvider(SavedAt)).SaveDossierAsync(WorkspaceId, ShortKey, draft,
            CancellationToken.None);
        return elsewhere.AddedPlans.Single().RequestHash;
    }

    private static DossierDraft Draft(Guid? expectedRevisionId) => new(DossierId, RevisionId, expectedRevisionId, "Pump review",
        "Field notes", "The pump holds.", new DossierPageDraft(MainPageId, "Overview", "The pump was checked."), [], []);

    // A draft with empty subpages, and one statement on its main page that lists sources outside the index.
    private static DossierDraft Draft(int subpages, int citations)
    {
        DossierDraft draft = Draft(expectedRevisionId: null) with
        {
            Subpages = [.. Enumerable.Range(0, subpages).Select(static number => new DossierLinkDraft(new(Guid.NewGuid(), $"Page {number}", "")))]
        };
        return citations == 0 ? draft : draft with
        {
            MainPage = draft.MainPage with { Embeds = [new(StatementRevisionId, 0)] },
            Statements = [new(StatementId, StatementRevisionId, "The pump holds.",
                [.. Enumerable.Range(0, citations).Select(static number => new SourceReferenceDraft("Manual", $"page {number}", "It holds.", SavedAt))])]
        };
    }

    private void WithIndex() => _storage.AddIndex(new(WorkspaceId, ShortKey, "Research", ""));
}
