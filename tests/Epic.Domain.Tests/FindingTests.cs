using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Xunit;

namespace Epic.Domain.Tests;

[Trait("Requirement", "finding-boundary")]
public sealed class FindingTests
{
    [Fact]
    public void CreateDirect_PreservesOwnerAndTimeWithoutInventingFlagProvenance()
    {
        ConcernContentRevision revision = Samples.Revision();
        var finding = Finding.CreateDirect(new("finding-a"), new("owner-a"), revision, Samples.At);

        Assert.Equal("finding-a", finding.Id.Value);
        Assert.Equal("owner-a", finding.Owner.Value);
        Assert.Equal(finding.InitialContentRevisionId.Scope.RepositoryKey, finding.Repository);
        Assert.Null(finding.Origin.FlagId);
        Assert.Same(revision, finding.InitialContentRevision);
        Assert.Same(revision, finding.CurrentContentRevision);
        Assert.Equal(revision.Reference, finding.InitialContentRevisionId);
        Assert.Equal(revision.Reference, finding.CurrentContentRevisionId);
        Assert.Equal(Samples.At, finding.CreatedAt);
        Assert.Equal(Samples.At.Offset, finding.CreatedAt.Offset);
        Assert.Equal(finding.CreatedAt, finding.UpdatedAt);
        Assert.Empty(finding.Notes);
    }

    [Theory]
    [InlineData("id")]
    [InlineData("owner")]
    [InlineData("content")]
    public void CreateDirect_RequiredReferenceIsNull_RejectsIncompleteConcern(string parameter)
    {
        Assert.Throws<ArgumentNullException>(() => Finding.CreateDirect(
            parameter == "id" ? null! : new("finding-a"),
            parameter == "owner" ? null! : new("owner-a"),
            parameter == "content" ? null! : Samples.Revision(), Samples.At));
    }

    [Fact]
    public void Revise_AdvancesCurrentEvidenceAndPreservesTheInitialBasis()
    {
        Finding original = Samples.Finding();
        ConcernContentRevision next = Samples.Revision("revision-b", content: Samples.Content("Updated"));
        DateTimeOffset at = Samples.At.AddHours(1);

        Finding updated = original.Revise(next, at);

        Assert.Equal(original.Id, updated.Id);
        Assert.Equal(original.Owner, updated.Owner);
        Assert.Equal(original.Origin, updated.Origin);
        Assert.Same(original.InitialContentRevision, updated.InitialContentRevision);
        Assert.Same(next, updated.CurrentContentRevision);
        Assert.Equal(original.CreatedAt, updated.CreatedAt);
        Assert.Equal(at, updated.UpdatedAt);
        Assert.Equal("revision-a", original.CurrentContentRevisionId.RevisionId.Value);
    }

    [Theory]
    [InlineData("repository-b", "revision-b", "Concern")]
    [InlineData("repository-a", "revision-a", "Changed under an old identity")]
    public void Revise_CrossScopeOrRewrittenIdentity_RejectsTheTransition(string repository, string revision, string title)
    {
        Finding finding = Samples.Finding();

        Assert.Throws<ArgumentException>(() => finding.Revise(Samples.Revision(revision, repository, Samples.Content(title)), Samples.At));
        Assert.Equal("revision-a", finding.CurrentContentRevisionId.RevisionId.Value);
    }

    [Fact]
    public void Revise_IdenticalCurrentRevision_IsANoOp()
    {
        Finding finding = Samples.Finding();

        Assert.Same(finding, finding.Revise(Samples.Revision(), Samples.At.AddMinutes(1)));
    }

    [Fact]
    public void Revise_ReturnToInitialIdentity_RequiresANewRevision()
    {
        Finding original = Samples.Finding();
        Finding updated = original.Revise(Samples.Revision("revision-b"), Samples.At);

        Assert.Throws<ArgumentException>(() => updated.Revise(original.InitialContentRevision, Samples.At));
    }

    [Fact]
    public void Revise_TimeBeforeLastChange_RejectsBackdatedTransition()
    {
        Finding finding = Samples.Finding().Revise(Samples.Revision("revision-b"), Samples.At.AddHours(1));

        Assert.Throws<ArgumentOutOfRangeException>(() => finding.Revise(Samples.Revision("revision-c"), Samples.At));
    }

    [Fact]
    [Trait("Requirement", "finding-note-ownership")]
    public void Notes_ChangeThroughFindingWithoutChangingEvidence()
    {
        Finding finding = Samples.Finding();
        var id = new NoteId("note-a");
        var placement = new Epic.Reviews.Domain.Code.CodeReference(new("repository-a"), "commit", "file.cs");
        Finding added = finding.AddNote(id, "Original", Samples.At, placement);
        Finding edited = added.EditNote(id, "Edited", Samples.At.AddMinutes(1));
        Finding cleared = edited.EditNote(id, "Edited", Samples.At.AddMinutes(2), null);
        Finding removed = cleared.RemoveNote(id, Samples.At.AddMinutes(3));

        Assert.Empty(finding.Notes);
        Assert.Equal("Original", Assert.Single(added.Notes).Body);
        Note note = Assert.Single(edited.Notes);
        Assert.Equal(finding.Id, note.FindingId);
        Assert.Equal(id, note.Id);
        Assert.Equal("Edited", note.Body);
        Assert.Equal(placement, note.Placement);
        Assert.Equal(Samples.At, note.CreatedAt);
        Assert.Equal(edited.UpdatedAt, note.UpdatedAt);
        Assert.Null(Assert.Single(cleared.Notes).Placement);
        Assert.Empty(removed.Notes);
        Assert.Same(finding.CurrentContentRevision, removed.CurrentContentRevision);
        Assert.Throws<ArgumentException>(() => added.AddNote(id, "Duplicate", Samples.At));
        Assert.Throws<ArgumentException>(() => finding.EditNote(id, "Absent", Samples.At));
        Assert.Throws<ArgumentException>(() => finding.RemoveNote(id, Samples.At));
        Assert.Throws<ArgumentException>(() => added.EditNote(id, " ", Samples.At));
        Assert.Throws<ArgumentOutOfRangeException>(() => edited.RemoveNote(id, Samples.At));
    }

    [Fact]
    [Trait("Requirement", "finding-note-ownership")]
    public void Rehydrate_RejectsForeignDuplicateOrOutOfLifetimeNotes()
    {
        Finding finding = Samples.Finding();
        Note note = Assert.Single(finding.AddNote(new("note-a"), "Body", Samples.At).Notes);
        Note foreign = Finding.RestoreNote(new("other"), note.Id, "Body", Samples.At, Samples.At, null);
        Note late = Finding.RestoreNote(finding.Id, note.Id, "Body", Samples.At, Samples.At.AddMinutes(1), null);

        Finding Restore(params Note[] notes) => Finding.Rehydrate(finding.Id, finding.Owner, null,
            finding.InitialContentRevision, finding.CurrentContentRevision, finding.CreatedAt, finding.UpdatedAt, notes);

        Assert.Throws<ArgumentException>(() => Restore(foreign));
        Assert.Throws<ArgumentException>(() => Restore(note, note));
        Assert.Throws<ArgumentException>(() => Restore(late));
    }
}
