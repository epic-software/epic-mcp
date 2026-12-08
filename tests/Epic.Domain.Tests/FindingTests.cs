using Epic.Primitives;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;

namespace Epic.Domain.Tests;

/// <summary>
/// Checks finding lifecycle, immutable evidence and note ownership against in-memory domain objects.
/// </summary>
[Property("Requirement", "finding-boundary")]
public sealed class FindingTests
{
    private Finding Sut { get; } = Samples.Finding();

    [Test]
    public async Task CreateDirect_PreservesOwnerAndTimeWithoutInventingFlagProvenance()
    {
        // Arrange
        ConcernContentRevision revision = Samples.Revision();

        // Act
        var finding = Finding.CreateDirect(new("finding-a"), new("owner-a"), revision, Samples.At);

        // Assert
        await Assert.That(finding.Id.Value).IsEqualTo("finding-a");
        await Assert.That(finding.Owner.Value).IsEqualTo("owner-a");
        await Assert.That(finding.Repository).IsEqualTo(finding.InitialContentRevisionId.Scope.RepositoryKey);
        await Assert.That(finding.Origin.FlagId).IsNull();
        await Assert.That(finding.InitialContentRevision).IsSameReferenceAs(revision);
        await Assert.That(finding.CurrentContentRevision).IsSameReferenceAs(revision);
        await Assert.That(finding.InitialContentRevisionId).IsEqualTo(revision.Reference);
        await Assert.That(finding.CurrentContentRevisionId).IsEqualTo(revision.Reference);
        await Assert.That(finding.CreatedAt).IsEqualTo(Samples.At);
        await Assert.That(finding.CreatedAt.Offset).IsEqualTo(Samples.At.Offset);
        await Assert.That(finding.UpdatedAt).IsEqualTo(finding.CreatedAt);
        await Assert.That(finding.Notes).IsEmpty();
    }

    [Test]
    [Arguments("id")]
    [Arguments("owner")]
    [Arguments("content")]
    public async Task CreateDirect_RequiredReferenceIsNull_RejectsIncompleteConcern(string parameter)
    {
        // Arrange

        // Act
        Func<Finding> act = () => Finding.CreateDirect(
            parameter == "id" ? null! : new("finding-a"),
            parameter == "owner" ? null! : new("owner-a"),
            parameter == "content" ? null! : Samples.Revision(), Samples.At);

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentNullException>();
    }

    [Test]
    public async Task Revise_AdvancesCurrentEvidenceAndPreservesTheInitialBasis()
    {
        // Arrange
        Finding original = Sut;
        ConcernContentRevision next = Samples.Revision("revision-b", content: Samples.Content("Updated"));
        DateTimeOffset at = Samples.At.AddHours(1);

        // Act
        Finding updated = original.Revise(next, at);

        // Assert
        await Assert.That(updated.Id).IsEqualTo(original.Id);
        await Assert.That(updated.Owner).IsEqualTo(original.Owner);
        await Assert.That(updated.Origin).IsEqualTo(original.Origin);
        await Assert.That(updated.InitialContentRevision).IsSameReferenceAs(original.InitialContentRevision);
        await Assert.That(updated.CurrentContentRevision).IsSameReferenceAs(next);
        await Assert.That(updated.CreatedAt).IsEqualTo(original.CreatedAt);
        await Assert.That(updated.UpdatedAt).IsEqualTo(at);
        await Assert.That(original.CurrentContentRevisionId.RevisionId.Value).IsEqualTo("revision-a");
    }

    /// <summary>
    /// Rejects a finding revision that changes scope or rewrites a retained identity.
    /// </summary>
    [Test]
    [Arguments("repository-b", "revision-b", "Concern")]
    [Arguments("repository-a", "revision-a", "Changed under an old identity")]
    public async Task Revise_CrossScopeOrRewrittenIdentity_RejectsTheTransition(string repository, string revision, string title)
    {
        // Arrange
        Finding finding = Sut;

        // Act
        Func<Finding> act = () => finding.Revise(Samples.Revision(revision, repository, Samples.Content(title)), Samples.At);

        // Assert
        await Assert.That(act).ThrowsExactly<InputRuleException>();
        await Assert.That(finding.CurrentContentRevisionId.RevisionId.Value).IsEqualTo("revision-a");
    }

    [Test]
    public async Task Revise_IdenticalCurrentRevision_IsANoOp()
    {
        // Arrange
        Finding finding = Sut;

        // Act
        Finding actual = finding.Revise(Samples.Revision(), Samples.At.AddMinutes(1));

        // Assert
        await Assert.That(actual).IsSameReferenceAs(finding);
    }

    /// <summary>
    /// Requires a fresh revision identity even when a finding returns to its first evidence content.
    /// </summary>
    [Test]
    public async Task Revise_ReturnToInitialIdentity_RequiresANewRevision()
    {
        // Arrange
        Finding original = Sut;
        Finding updated = original.Revise(Samples.Revision("revision-b"), Samples.At);

        // Act
        Func<Finding> act = () => updated.Revise(original.InitialContentRevision, Samples.At);

        // Assert
        await Assert.That(act).ThrowsExactly<InputRuleException>();
    }

    [Test]
    public async Task Revise_TimeBeforeLastChange_RejectsBackdatedTransition()
    {
        // Arrange
        Finding finding = Sut.Revise(Samples.Revision("revision-b"), Samples.At.AddHours(1));

        // Act
        Func<Finding> act = () => finding.Revise(Samples.Revision("revision-c"), Samples.At);

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentOutOfRangeException>();
    }

    /// <summary>
    /// Keeps note changes within their finding and preserves the evidence revision.
    /// </summary>
    [Test]
    [Property("Requirement", "finding-note-ownership")]
    public async Task Notes_ChangeThroughFindingWithoutChangingEvidence()
    {
        // Arrange
        Finding finding = Sut;
        var id = new NoteId("note-a");
        var placement = new Epic.Reviews.Domain.Code.CodeReference(new("repository-a"), "commit", "file.cs");
        Finding added = finding.AddNote(id, "Original", Samples.At, placement);
        Finding edited = added.EditNote(id, "Edited", Samples.At.AddMinutes(1));
        Finding cleared = edited.EditNote(id, "Edited", Samples.At.AddMinutes(2), null);

        // Act
        Finding removed = cleared.RemoveNote(id, Samples.At.AddMinutes(3));

        // Assert
        await Assert.That(finding.Notes).IsEmpty();
        await Assert.That((added.Notes.Single()).Body).IsEqualTo("Original");
        Note note = await Assert.That(edited.Notes).HasSingleItem();
        await Assert.That(note.FindingId).IsEqualTo(finding.Id);
        await Assert.That(note.Id).IsEqualTo(id);
        await Assert.That(note.Body).IsEqualTo("Edited");
        await Assert.That(note.Placement).IsEqualTo(placement);
        await Assert.That(note.CreatedAt).IsEqualTo(Samples.At);
        await Assert.That(note.UpdatedAt).IsEqualTo(edited.UpdatedAt);
        await Assert.That((cleared.Notes.Single()).Placement).IsNull();
        await Assert.That(removed.Notes).IsEmpty();
        await Assert.That(removed.CurrentContentRevision).IsSameReferenceAs(finding.CurrentContentRevision);
        await Assert.That(() => added.AddNote(id, "Duplicate", Samples.At)).ThrowsExactly<InputRuleException>();
        await Assert.That(() => finding.EditNote(id, "Absent", Samples.At)).ThrowsExactly<InputRuleException>();
        await Assert.That(() => finding.RemoveNote(id, Samples.At)).ThrowsExactly<InputRuleException>();
        await Assert.That(() => added.EditNote(id, " ", Samples.At)).ThrowsExactly<InputRuleException>();
        await Assert.That(() => edited.RemoveNote(id, Samples.At)).ThrowsExactly<ArgumentOutOfRangeException>();
    }

    /// <summary>
    /// Rejects retained notes whose owner, identity or lifetime conflicts with the finding.
    /// </summary>
    [Test]
    [Property("Requirement", "finding-note-ownership")]
    public async Task Rehydrate_RejectsForeignDuplicateOrOutOfLifetimeNotes()
    {
        // Arrange
        Finding finding = Sut;

        // Act
        EvidenceList<Note> actual = finding.AddNote(new("note-a"), "Body", Samples.At).Notes;

        // Assert
        Note note = await Assert.That(actual).HasSingleItem();
        Note foreign = Finding.RestoreNote(new("other"), note.Id, "Body", Samples.At, Samples.At, null);
        Note late = Finding.RestoreNote(finding.Id, note.Id, "Body", Samples.At, Samples.At.AddMinutes(1), null);

        Finding Restore(params Note[] notes) => Finding.Rehydrate(finding.Id, finding.Owner, null,
            finding.InitialContentRevision, finding.CurrentContentRevision, finding.CreatedAt, finding.UpdatedAt, notes);

        await Assert.That(() => Restore(foreign)).ThrowsExactly<InputRuleException>();
        await Assert.That(() => Restore(note, note)).ThrowsExactly<InputRuleException>();
        await Assert.That(() => Restore(late)).ThrowsExactly<InputRuleException>();
    }
}
