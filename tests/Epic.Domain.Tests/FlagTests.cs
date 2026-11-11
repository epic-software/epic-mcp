using Epic.Labs.Findings.Domain;
using Epic.Labs.Findings.Domain.Flag;
using Xunit;

namespace Epic.Domain.Tests;

[Trait("Requirement", "flag-decisions")]
public sealed class FlagTests
{
    [Fact]
    public void Raise_KeepsRaisingAttributionSeparateFromReporter()
    {
        var reporter = new Reporter("Concern author", "CA", "supplied-subject");
        var revision = Samples.Revision(content: Samples.Content(reporter: reporter));

        var flag = Flag.Raise(new("flag-a"), new("owner-a"), revision, Samples.At, "Different raiser");

        Assert.Equal(FlagState.Raised, flag.State);
        Assert.Null(flag.Decision);
        Assert.Equal("Different raiser", flag.RaisedBy);
        Assert.Same(reporter, flag.DraftContentRevision.Content.Reporter);
        Assert.Equal(Samples.At.Offset, flag.RaisedAt.Offset);
        Assert.Null(Samples.Flag().DraftContentRevision.Content.Reporter);
    }

    [Fact]
    public void Revise_RaisedContent_ReplacesEvidenceWithoutChangingIdentityOrProvenance()
    {
        var flag = Samples.Flag();
        var next = Samples.Revision("revision-b");

        var updated = flag.Revise(next);

        Assert.Equal(flag.Id, updated.Id);
        Assert.Equal(flag.Owner, updated.Owner);
        Assert.Equal(flag.DraftContentRevisionId.Scope.RepositoryKey, updated.Repository);
        Assert.Equal(flag.RaisedAt, updated.RaisedAt);
        Assert.Equal(flag.RaisedBy, updated.RaisedBy);
        Assert.Same(next, updated.DraftContentRevision);
        Assert.Equal("revision-a", flag.DraftContentRevisionId.RevisionId.Value);
        Assert.Same(flag, flag.Revise(Samples.Revision()));
        Assert.Throws<ArgumentException>(() => flag.Revise(Samples.Revision("revision-b", "repository-b")));
        Assert.Throws<ArgumentException>(() => flag.Revise(Samples.Revision(content: Samples.Content("Rewritten"))));
    }

    [Fact]
    public void Accept_ProducesBothLocalStatesAndPinsTheExactReviewedRevision()
    {
        var raised = Samples.Flag();
        var at = Samples.At.AddMinutes(1);

        var result = raised.Accept(new("finding-b"), new("operation-a"), "Decision authority", at);

        Assert.Equal(FlagState.Raised, raised.State);
        Assert.Equal(FlagState.Accepted, result.Flag.State);
        Assert.Equal(raised.Id, result.Flag.Id);
        Assert.Equal(new FindingId("finding-b"), result.Flag.Decision!.FindingId);
        Assert.Equal(raised.Id, result.InitialFinding.Origin.FlagId);
        Assert.Equal(raised.Owner, result.InitialFinding.Owner);
        Assert.Same(raised.DraftContentRevision, result.InitialFinding.InitialContentRevision);
        Assert.Same(raised.DraftContentRevision, result.InitialFinding.CurrentContentRevision);
        Assert.Equal(raised.DraftContentRevisionId, result.Flag.Decision.AcceptedContentRevisionId);
        Assert.Equal("Decision authority", result.Flag.Decision.DecidedBy);
        Assert.Equal(at, result.InitialFinding.CreatedAt);
    }

    [Fact]
    public void Accept_IdenticalReplay_PreservesIdentityAndOriginalTimestampOffset()
    {
        var result = Samples.Flag().Accept(new("finding-a"), new("operation-a"), "authority", Samples.At);
        var replayTime = Samples.At.ToOffset(TimeSpan.FromHours(-4));

        var replay = result.Flag.Accept(new("finding-a"), new("operation-a"), "authority", replayTime);

        Assert.Same(result.Flag, replay.Flag);
        Assert.Equal(result.InitialFinding.Id, replay.InitialFinding.Id);
        Assert.Equal(result.InitialFinding.CreatedAt.Offset, replay.InitialFinding.CreatedAt.Offset);
        Assert.Equal(result.Flag.Decision, replay.Flag.Decision);
    }

    [Theory]
    [InlineData("finding-b", "operation-a", "authority", 0)]
    [InlineData("finding-a", "operation-b", "authority", 0)]
    [InlineData("finding-a", "operation-a", "other authority", 0)]
    [InlineData("finding-a", "operation-a", "authority", 1)]
    public void Accept_ChangedTerminalReplay_RejectsConflictingDecision(string finding, string operation, string authority, int minutes)
    {
        var accepted = Samples.Flag().Accept(new("finding-a"), new("operation-a"), "authority", Samples.At).Flag;

        Assert.Throws<InvalidOperationException>(() => accepted.Accept(new(finding), new(operation), authority, Samples.At.AddMinutes(minutes)));
    }

    [Fact]
    public void Accept_FindingAdvances_LeavesAcceptedEvidenceUnchanged()
    {
        var result = Samples.Flag().Accept(new("finding-a"), new("operation-a"), "authority", Samples.At);

        var updated = result.InitialFinding.Revise(Samples.Revision("revision-b"), Samples.At.AddMinutes(1));

        Assert.Equal("revision-a", result.Flag.Decision!.AcceptedContentRevisionId!.RevisionId.Value);
        Assert.Equal("revision-a", updated.InitialContentRevisionId.RevisionId.Value);
        Assert.Equal("revision-b", updated.CurrentContentRevisionId.RevisionId.Value);
    }

    [Fact]
    public void Dismiss_IsTerminalRetainsEvidenceAndReplaysOnlyTheSameDecision()
    {
        var raised = Samples.Flag();
        var dismissed = raised.Dismiss(new("dismiss-a"), "authority", Samples.At, "Exact reason");

        Assert.Equal(FlagState.Dismissed, dismissed.State);
        Assert.Same(raised.DraftContentRevision, dismissed.DraftContentRevision);
        Assert.Null(dismissed.Decision!.FindingId);
        Assert.Null(dismissed.Decision.AcceptedContentRevisionId);
        Assert.Equal("Exact reason", dismissed.Decision.Reason);
        Assert.Same(dismissed, dismissed.Dismiss(new("dismiss-a"), "authority", Samples.At, "Exact reason"));
        Assert.Throws<InvalidOperationException>(() => dismissed.Dismiss(new("dismiss-a"), "authority", Samples.At, "Other reason"));
        Assert.Throws<InvalidOperationException>(() => dismissed.Accept(new("finding-a"), new("accept-a"), "authority", Samples.At));
        Assert.Throws<InvalidOperationException>(() => dismissed.Revise(Samples.Revision("revision-b")));
    }

    [Fact]
    public void AcceptedFlag_RejectsDismissalAndContentEdits()
    {
        var accepted = Samples.Flag().Accept(new("finding-a"), new("operation-a"), "authority", Samples.At).Flag;

        Assert.Throws<InvalidOperationException>(() => accepted.Dismiss(new("dismiss-a"), "authority", Samples.At));
        Assert.Throws<InvalidOperationException>(() => accepted.Revise(Samples.Revision("revision-b")));
    }

    [Fact]
    public void Dismiss_WithoutAReason_DoesNotInventAMandatoryReasonPolicy()
    {
        var dismissed = Samples.Flag().Dismiss(new("dismiss-a"), "authority", Samples.At);

        Assert.Null(dismissed.Decision!.Reason);
    }

    [Fact]
    public void Decisions_InvalidInputsOrTime_LeaveRaisedStateUnchanged()
    {
        var flag = Samples.Flag();

        Assert.Throws<ArgumentNullException>(() => flag.Accept(null!, new("operation-a"), "authority", Samples.At));
        Assert.Throws<ArgumentNullException>(() => flag.Accept(new("finding-a"), null!, "authority", Samples.At));
        Assert.Throws<ArgumentException>(() => flag.Accept(new("finding-a"), new("operation-a"), " ", Samples.At));
        Assert.Throws<ArgumentOutOfRangeException>(() => flag.Accept(new("finding-a"), new("operation-a"), "authority", Samples.At.AddTicks(-1)));
        Assert.Throws<ArgumentNullException>(() => flag.Dismiss(null!, "authority", Samples.At));
        Assert.Throws<ArgumentException>(() => flag.Dismiss(new("operation-a"), " ", Samples.At));
        Assert.Throws<ArgumentOutOfRangeException>(() => flag.Dismiss(new("operation-a"), "authority", Samples.At.AddTicks(-1)));
        Assert.Equal(FlagState.Raised, flag.State);
        Assert.Null(flag.Decision);
    }

    [Fact]
    public void Raise_MissingIdentityOwnerContentOrAttribution_IsRejected()
    {
        Assert.Throws<ArgumentNullException>(() => Flag.Raise(null!, new("owner-a"), Samples.Revision(), Samples.At, "raiser"));
        Assert.Throws<ArgumentNullException>(() => Flag.Raise(new("flag-a"), null!, Samples.Revision(), Samples.At, "raiser"));
        Assert.Throws<ArgumentNullException>(() => Flag.Raise(new("flag-a"), new("owner-a"), null!, Samples.At, "raiser"));
        Assert.Throws<ArgumentException>(() => Flag.Raise(new("flag-a"), new("owner-a"), Samples.Revision(), Samples.At, " "));
    }
}
