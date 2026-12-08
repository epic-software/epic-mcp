using System.Text;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Flag;

namespace Epic.Domain.Tests;

[Property("Boundary", "Domain")]
public sealed class FlagRehydrationTests
{
    private Flag Sut { get; } = Flag.Raise(new("flag-1"), new("owner"), Revision(), RaisedAt, "raiser", Samples.FlagSource);

    private static readonly DateTimeOffset RaisedAt = new(2026, 3, 4, 5, 6, 7, TimeSpan.FromHours(2));
    private static readonly DateTimeOffset DecidedAt = RaisedAt.AddHours(3);

    [Test, Property("Requirement", "flag-rehydration")]
    public async Task Rehydrate_RaisedState_EqualsTheFlagThatWasRaised()
    {
        // Arrange
        Flag raised = Sut;

        // Act
        var restored = Flag.Rehydrate(raised.Id, raised.Owner, raised.DraftContentRevision, raised.RaisedAt, raised.RaisedBy, raised.Source,
            FlagState.Raised, null, null, null, null, null);

        // Assert
        await Assert.That(restored.State).IsEqualTo(FlagState.Raised);
        await Assert.That(restored.Decision).IsNull();
        await Assert.That(RaisedAt.EqualsExact(restored.RaisedAt)).IsTrue();
        await Assert.That(restored.RaisedBy).IsEqualTo("raiser");
        await Assert.That(restored.Source).IsEqualTo(raised.Source);
        await Assert.That(restored.DraftContentRevision).IsSameReferenceAs(raised.DraftContentRevision);
    }

    [Test, Property("Requirement", "flag-rehydration")]
    public async Task Rehydrate_AcceptedState_RestoresTheDecisionWithoutReplayingAcceptance()
    {
        // Arrange
        Flag accepted = Sut
            .Accept(new("finding-1"), new("accept-operation"), "decider", DecidedAt).Flag;

        // Act
        var restored = Flag.Rehydrate(accepted.Id, accepted.Owner, accepted.DraftContentRevision, RaisedAt, "raiser", Samples.FlagSource,
            FlagState.Accepted, new("accept-operation"), "decider", DecidedAt, new("finding-1"), null);

        // Assert
        await Assert.That(restored.Decision).IsEqualTo(accepted.Decision);
        await Assert.That(restored.Source).IsEqualTo(accepted.Source);
        await Assert.That(restored.Decision!.AcceptedContentRevisionId).IsEqualTo(accepted.DraftContentRevisionId);
        await Assert.That(DecidedAt.EqualsExact(restored.Decision.DecidedAt)).IsTrue();
    }

    [Test, Property("Requirement", "flag-rehydration")]
    public async Task Rehydrate_DismissedState_RestoresTheReasonAndNoFinding()
    {
        // Arrange
        Flag dismissed = Sut
            .Dismiss(new("dismiss-operation"), "decider", DecidedAt, "Not reproducible.");

        // Act
        var restored = Flag.Rehydrate(dismissed.Id, dismissed.Owner, dismissed.DraftContentRevision, RaisedAt, "raiser", Samples.FlagSource,
            FlagState.Dismissed, new("dismiss-operation"), "decider", DecidedAt, null, "Not reproducible.");

        // Assert
        await Assert.That(restored.Decision).IsEqualTo(dismissed.Decision);
        await Assert.That(restored.Source).IsEqualTo(dismissed.Source);
        await Assert.That(restored.Decision!.FindingId).IsNull();
        await Assert.That(restored.Decision.AcceptedContentRevisionId).IsNull();
        await Assert.That(restored.Decision.Reason).IsEqualTo("Not reproducible.");
    }

    [Test, Property("Requirement", "flag-rehydration")]
    public async Task Rehydrate_RestoredRaisedFlag_StillAcceptsTransitions()
    {
        // Arrange
        var restored = Flag.Rehydrate(new("flag-1"), new("owner"), Revision(), RaisedAt, "raiser", null, FlagState.Raised, null, null, null, null, null);

        // Act
        FlagAcceptance acceptance = restored.Accept(new("finding-1"), new("accept-operation"), "decider", DecidedAt);

        // Assert
        await Assert.That(acceptance.Flag.State).IsEqualTo(FlagState.Accepted);
        await Assert.That(acceptance.Flag.Source).IsNull();
        await Assert.That(acceptance.InitialFinding.Origin.FlagId).IsEqualTo(new FlagId("flag-1"));
    }

    [Test, Property("Requirement", "flag-rehydration")]
    [Arguments(FlagState.Raised, true, true, "finding-1", null)]
    [Arguments(FlagState.Raised, false, false, null, "reason")]
    [Arguments(FlagState.Accepted, true, true, null, null)]
    [Arguments(FlagState.Accepted, false, true, "finding-1", null)]
    [Arguments(FlagState.Accepted, true, false, "finding-1", null)]
    [Arguments(FlagState.Dismissed, true, true, "finding-1", null)]
    [Arguments((FlagState)99, true, true, null, null)]
    public async Task Rehydrate_StateAndDecisionDisagree_IsRejected(FlagState state, bool withOperation, bool withTime, string? findingId, string? reason)
    {
        // Arrange

        // Act
        Func<Flag> act = () => Flag.Rehydrate(new("flag-1"), new("owner"), Revision(), RaisedAt, "raiser", null, state,
            withOperation ? new OperationKey("operation") : null,
            withOperation || withTime ? "decider" : null,
            withTime ? DecidedAt : null,
            findingId is null ? null : new FindingId(findingId),
            reason);

        // Assert
        await Assert.That(act).ThrowsExactly<ReviewRuleException>();
    }

    [Test, Property("Requirement", "flag-rehydration")]
    public async Task Rehydrate_DecisionBeforeRaising_IsRejected()
    {
        // Arrange

        // Act
        Func<Flag> act = () => Flag.Rehydrate(new("flag-1"), new("owner"), Revision(), RaisedAt, "raiser", null,
            FlagState.Dismissed, new("operation"), "decider", RaisedAt.AddSeconds(-1), null, null);

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentOutOfRangeException>();
    }

    [Test, Property("Requirement", "flag-rehydration")]
    [Arguments(null)]
    [Arguments(" ")]
    public async Task Rehydrate_TerminalStateWithoutActor_IsRejected(string? decidedBy)
    {
        // Arrange

        // Act
        Func<Flag> act = () => Flag.Rehydrate(new("flag-1"), new("owner"), Revision(), RaisedAt, "raiser", null,
            FlagState.Dismissed, new("operation"), decidedBy, DecidedAt, null, null);

        // Assert
        await Assert.That(act).ThrowsExactly<ReviewRuleException>();
    }

    private static ConcernContentRevision Revision() => new(
        new RevisionReference(new RepositoryAdmissionScope(new RepositoryKey("repo")), new RevisionId("r1")),
        1,
        new ConcernContent("Title", "Description", new Severity("High")),
        Encoding.UTF8.GetBytes("Report\r\n"));
}
