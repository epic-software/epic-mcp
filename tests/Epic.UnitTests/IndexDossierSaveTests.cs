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

    private void WithIndex() => _storage.AddIndex(new(WorkspaceId, ShortKey, "Research", ""));
}
