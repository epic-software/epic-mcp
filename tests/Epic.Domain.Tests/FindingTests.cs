using Epic.Domain.Reviews;
using Xunit;

namespace Epic.Domain.Tests;

[Trait("Requirement", "finding-boundary")]
public sealed class FindingTests
{
    [Fact]
    public void CreateDirect_PreservesOwnerAndTimeWithoutInventingFlagProvenance()
    {
        var revision = Samples.Revision();
        var finding = Finding.CreateDirect(new("finding-a"), new("owner-a"), revision, Samples.At);

        Assert.Equal("finding-a", finding.Id.Value);
        Assert.Equal("owner-a", finding.Owner.Value);
        Assert.Null(finding.Origin.FlagId);
        Assert.Same(revision, finding.InitialContentRevision);
        Assert.Same(revision, finding.CurrentContentRevision);
        Assert.Equal(revision.Reference, finding.InitialContentRevisionId);
        Assert.Equal(revision.Reference, finding.CurrentContentRevisionId);
        Assert.Equal(Samples.At, finding.CreatedAt);
        Assert.Equal(Samples.At.Offset, finding.CreatedAt.Offset);
        Assert.Equal(finding.CreatedAt, finding.UpdatedAt);
        Assert.Empty(finding.RemarkIds);
    }

    [Theory]
    [InlineData("id")] [InlineData("owner")] [InlineData("content")]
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
        var original = Samples.Finding();
        var next = Samples.Revision("revision-b", content: Samples.Content("Updated"));
        var at = Samples.At.AddHours(1);

        var updated = original.Revise(next, at);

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
        var finding = Samples.Finding();

        Assert.Throws<ArgumentException>(() => finding.Revise(Samples.Revision(revision, repository, Samples.Content(title)), Samples.At));
        Assert.Equal("revision-a", finding.CurrentContentRevisionId.RevisionId.Value);
    }

    [Fact]
    public void Revise_IdenticalCurrentRevision_IsANoOp()
    {
        var finding = Samples.Finding();

        Assert.Same(finding, finding.Revise(Samples.Revision(), Samples.At.AddMinutes(1)));
    }

    [Fact]
    public void Revise_ReturnToInitialIdentity_RequiresANewRevision()
    {
        var original = Samples.Finding();
        var updated = original.Revise(Samples.Revision("revision-b"), Samples.At);

        Assert.Throws<ArgumentException>(() => updated.Revise(original.InitialContentRevision, Samples.At));
    }

    [Fact]
    public void Revise_TimeBeforeLastChange_RejectsBackdatedTransition()
    {
        var finding = Samples.Finding().Revise(Samples.Revision("revision-b"), Samples.At.AddHours(1));

        Assert.Throws<ArgumentOutOfRangeException>(() => finding.Revise(Samples.Revision("revision-c"), Samples.At));
    }

    [Fact]
    public void LinkRemark_RetainsIndependentIdentityAndRejectsAnotherFinding()
    {
        var finding = Samples.Finding();
        var remark = new Remark(new("remark-a"), finding.Id, "Exact communication", Samples.At);

        var linked = finding.LinkRemark(remark, Samples.At);
        var changedRemark = remark.Revise("Updated communication", Samples.At.AddMinutes(1));

        Assert.Equal(remark.Id, Assert.Single(linked.RemarkIds));
        Assert.Empty(finding.RemarkIds);
        Assert.Same(linked, linked.LinkRemark(changedRemark, Samples.At.AddMinutes(1)));
        Assert.Equal("Exact communication", remark.Body);
        Assert.Equal("Updated communication", changedRemark.Body);
        Assert.Same(finding.CurrentContentRevision, linked.CurrentContentRevision);
        Assert.Throws<ArgumentException>(() => finding.LinkRemark(new(new("other"), new("other-finding"), "Body", Samples.At), Samples.At));
        Assert.Throws<ArgumentOutOfRangeException>(() => finding.LinkRemark(remark, Samples.At.AddTicks(-1)));
    }
}
