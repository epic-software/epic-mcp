using System.Text;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Flag;
using Xunit;

namespace Epic.Domain.Tests;

[Trait("Boundary", "Domain")]
public sealed class FlagRehydrationTests
{
    private static readonly DateTimeOffset RaisedAt = new(2026, 3, 4, 5, 6, 7, TimeSpan.FromHours(2));
    private static readonly DateTimeOffset DecidedAt = RaisedAt.AddHours(3);

    [Fact, Trait("Requirement", "flag-rehydration")]
    public void Rehydrate_RaisedState_EqualsTheFlagThatWasRaised()
    {
        var raised = Flag.Raise(new("flag-1"), new("owner"), Revision(), RaisedAt, "raiser", Samples.FlagSource);

        var restored = Flag.Rehydrate(raised.Id, raised.Owner, raised.DraftContentRevision, raised.RaisedAt, raised.RaisedBy, raised.Source,
            FlagState.Raised, null, null, null, null, null);

        Assert.Equal(FlagState.Raised, restored.State);
        Assert.Null(restored.Decision);
        Assert.True(RaisedAt.EqualsExact(restored.RaisedAt));
        Assert.Equal("raiser", restored.RaisedBy);
        Assert.Equal(raised.Source, restored.Source);
        Assert.Same(raised.DraftContentRevision, restored.DraftContentRevision);
    }

    [Fact, Trait("Requirement", "flag-rehydration")]
    public void Rehydrate_AcceptedState_RestoresTheDecisionWithoutReplayingAcceptance()
    {
        Flag accepted = Flag.Raise(new("flag-1"), new("owner"), Revision(), RaisedAt, "raiser", Samples.FlagSource)
            .Accept(new("finding-1"), new("accept-operation"), "decider", DecidedAt).Flag;

        var restored = Flag.Rehydrate(accepted.Id, accepted.Owner, accepted.DraftContentRevision, RaisedAt, "raiser", Samples.FlagSource,
            FlagState.Accepted, new("accept-operation"), "decider", DecidedAt, new("finding-1"), null);

        Assert.Equal(accepted.Decision, restored.Decision);
        Assert.Equal(accepted.Source, restored.Source);
        Assert.Equal(accepted.DraftContentRevisionId, restored.Decision!.AcceptedContentRevisionId);
        Assert.True(DecidedAt.EqualsExact(restored.Decision.DecidedAt));
    }

    [Fact, Trait("Requirement", "flag-rehydration")]
    public void Rehydrate_DismissedState_RestoresTheReasonAndNoFinding()
    {
        Flag dismissed = Flag.Raise(new("flag-1"), new("owner"), Revision(), RaisedAt, "raiser", Samples.FlagSource)
            .Dismiss(new("dismiss-operation"), "decider", DecidedAt, "Not reproducible.");

        var restored = Flag.Rehydrate(dismissed.Id, dismissed.Owner, dismissed.DraftContentRevision, RaisedAt, "raiser", Samples.FlagSource,
            FlagState.Dismissed, new("dismiss-operation"), "decider", DecidedAt, null, "Not reproducible.");

        Assert.Equal(dismissed.Decision, restored.Decision);
        Assert.Equal(dismissed.Source, restored.Source);
        Assert.Null(restored.Decision!.FindingId);
        Assert.Null(restored.Decision.AcceptedContentRevisionId);
        Assert.Equal("Not reproducible.", restored.Decision.Reason);
    }

    [Fact, Trait("Requirement", "flag-rehydration")]
    public void Rehydrate_RestoredRaisedFlag_StillAcceptsTransitions()
    {
        var restored = Flag.Rehydrate(new("flag-1"), new("owner"), Revision(), RaisedAt, "raiser", null, FlagState.Raised, null, null, null, null, null);

        FlagAcceptance acceptance = restored.Accept(new("finding-1"), new("accept-operation"), "decider", DecidedAt);

        Assert.Equal(FlagState.Accepted, acceptance.Flag.State);
        Assert.Null(acceptance.Flag.Source);
        Assert.Equal(new FlagId("flag-1"), acceptance.InitialFinding.Origin.FlagId);
    }

    [Theory, Trait("Requirement", "flag-rehydration")]
    [InlineData(FlagState.Raised, true, true, "finding-1", null)]
    [InlineData(FlagState.Raised, false, false, null, "reason")]
    [InlineData(FlagState.Accepted, true, true, null, null)]
    [InlineData(FlagState.Accepted, false, true, "finding-1", null)]
    [InlineData(FlagState.Accepted, true, false, "finding-1", null)]
    [InlineData(FlagState.Dismissed, true, true, "finding-1", null)]
    [InlineData((FlagState)99, true, true, null, null)]
    public void Rehydrate_StateAndDecisionDisagree_IsRejected(FlagState state, bool withOperation, bool withTime, string? findingId, string? reason)
    {
        Assert.ThrowsAny<ArgumentException>(() => Flag.Rehydrate(new("flag-1"), new("owner"), Revision(), RaisedAt, "raiser", null, state,
            withOperation ? new OperationKey("operation") : null,
            withOperation || withTime ? "decider" : null,
            withTime ? DecidedAt : null,
            findingId is null ? null : new FindingId(findingId),
            reason));
    }

    [Fact, Trait("Requirement", "flag-rehydration")]
    public void Rehydrate_DecisionBeforeRaising_IsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Flag.Rehydrate(new("flag-1"), new("owner"), Revision(), RaisedAt, "raiser", null,
            FlagState.Dismissed, new("operation"), "decider", RaisedAt.AddSeconds(-1), null, null));
    }

    [Theory, Trait("Requirement", "flag-rehydration")]
    [InlineData(null)]
    [InlineData(" ")]
    public void Rehydrate_TerminalStateWithoutActor_IsRejected(string? decidedBy)
    {
        Assert.ThrowsAny<ArgumentException>(() => Flag.Rehydrate(new("flag-1"), new("owner"), Revision(), RaisedAt, "raiser", null,
            FlagState.Dismissed, new("operation"), decidedBy, DecidedAt, null, null));
    }

    private static ConcernContentRevision Revision() => new(
        new RevisionReference(new RepositoryAdmissionScope(new RepositoryKey("repo")), new RevisionId("r1")),
        1,
        new ConcernContent("Title", "Description", new Severity("High")),
        Encoding.UTF8.GetBytes("Report\r\n"));
}
