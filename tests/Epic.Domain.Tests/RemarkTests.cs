using Epic.Domain.Reviews;
using Epic.Domain.Reviews.Code;
using Xunit;

namespace Epic.Domain.Tests;

[Trait("Requirement", "remark-boundary")]
public sealed class RemarkTests
{
    [Fact]
    public void Revise_RetainsIdentityAndCreationProvenanceWhileEditingBodyAndPlacement()
    {
        var reference = new CodeReference(new("repository-a"), "commit-a", "src/code.cs");
        var original = new Remark(new("remark-a"), new("finding-a"), " Authored body ", Samples.At, reference);
        var at = Samples.At.AddHours(1);

        var updated = original.Revise(" Replacement body ", at);

        Assert.Equal(original.Id, updated.Id);
        Assert.Equal(original.FindingId, updated.FindingId);
        Assert.Equal(original.CreatedAt.Offset, updated.CreatedAt.Offset);
        Assert.Equal(original.CreatedAt, updated.CreatedAt);
        Assert.Equal(at, updated.UpdatedAt);
        Assert.Equal(" Replacement body ", updated.Body);
        Assert.Null(updated.Placement);
        Assert.Same(reference, original.Placement);
        Assert.Equal(" Authored body ", original.Body);
    }

    [Fact]
    public void MissingBodyOrBackdatedEdit_RejectsTheTransition()
    {
        var remark = new Remark(new("remark-a"), new("finding-a"), "Body", Samples.At);

        Assert.Throws<ArgumentException>(() => remark.Revise(" ", Samples.At));
        Assert.Throws<ArgumentOutOfRangeException>(() => remark.Revise("Changed", Samples.At.AddTicks(-1)));
        Assert.Throws<ArgumentNullException>(() => new Remark(null!, new("finding-a"), "Body", Samples.At));
        Assert.Throws<ArgumentNullException>(() => new Remark(new("remark-a"), null!, "Body", Samples.At));
        Assert.Equal("Body", remark.Body);
    }
}
