using Epic.Primitives;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Flag;

namespace Epic.Domain.Tests;

/// <summary>
/// Exercises flag revision and terminal decision rules against in-memory domain objects.
/// </summary>
[Property("Requirement", "flag-decisions")]
public sealed class FlagTests
{
    private Flag Sut { get; } = Samples.Flag();

    /// <summary>
    /// Attaching the initial hosted source preserves the admitted observation and leaves the original intact.
    /// </summary>
    [Test]
    [Property("Requirement", "BR-REVIEW-PROVENANCE")]
    public async Task WithVerifiedHostedRepository_UnqualifiedRaisedFlag_PreservesAdmittedObservation()
    {
        Flag original = Samples.Flag();
        var repository = new FlagHostedRepository("github", "https://github.com/team", "784", new("https://github.com/"), CommitUrl: null);

        Flag qualified = original.WithVerifiedHostedRepository(repository);

        await Assert.That(original.Source).IsEqualTo(Samples.FlagSource);
        await Assert.That(qualified.Source).IsEqualTo(new FlagSource(Samples.FlagSource.Branch, Samples.FlagSource.Commit, repository));
        await Assert.That(qualified.Id).IsEqualTo(original.Id);
        await Assert.That(qualified.Owner).IsEqualTo(original.Owner);
        await Assert.That(qualified.DraftContentRevision).IsSameReferenceAs(original.DraftContentRevision);
        await Assert.That(original.RaisedAt.EqualsExact(qualified.RaisedAt)).IsTrue();
        await Assert.That(qualified.RaisedBy).IsEqualTo(original.RaisedBy);
        await Assert.That(qualified.State).IsEqualTo(FlagState.Raised);
        await Assert.That(qualified.Decision).IsNull();
    }

    /// <summary>
    /// Qualification rejects a legacy Flag, a terminal Flag, and a Flag whose hosted identity was already retained.
    /// </summary>
    [Test]
    [Arguments("legacy")]
    [Arguments("dismissed")]
    [Arguments("qualified")]
    [Property("Requirement", "BR-REVIEW-PROVENANCE")]
    public async Task WithVerifiedHostedRepository_SourceCannotBeQualified_RejectsTransition(string state)
    {
        Flag raised = Samples.Flag();
        var repository = new FlagHostedRepository("github", "https://github.com/team", "784", new("https://github.com/"), CommitUrl: null);
        Flag flag = state switch
        {
            "legacy" => Flag.Rehydrate(raised.Id, raised.Owner, raised.DraftContentRevision, raised.RaisedAt, raised.RaisedBy,
                null, FlagState.Raised, null, null, null, null, null),
            "dismissed" => raised.Dismiss(new("verdict"), "Reviewer", Samples.At),
            "qualified" => raised.WithVerifiedHostedRepository(repository),
            _ => throw new InvalidOperationException($"Unexpected Flag state {state}.")
        };

        InvalidOperationException error = (await Assert.That(() => flag.WithVerifiedHostedRepository(repository)).ThrowsExactly<InvalidOperationException>())!;

        await Assert.That(error.Message).Contains("unqualified local source", StringComparison.Ordinal);
    }

    [Test]
    public async Task Raise_KeepsRaisingAttributionSeparateFromReporter()
    {
        // Arrange
        var reporter = new Reporter("Concern author", "CA", "supplied-subject");
        ConcernContentRevision revision = Samples.Revision(content: Samples.Content(reporter: reporter));

        // Act
        var flag = Flag.Raise(new("flag-a"), new("owner-a"), revision, Samples.At, "Different raiser", Samples.FlagSource);

        // Assert
        await Assert.That(flag.State).IsEqualTo(FlagState.Raised);
        await Assert.That(flag.Decision).IsNull();
        await Assert.That(flag.RaisedBy).IsEqualTo("Different raiser");
        await Assert.That(flag.Source).IsEqualTo(Samples.FlagSource);
        await Assert.That(flag.DraftContentRevision.Content.Reporter).IsSameReferenceAs(reporter);
        await Assert.That(flag.RaisedAt.Offset).IsEqualTo(Samples.At.Offset);
        await Assert.That(Sut.DraftContentRevision.Content.Reporter).IsNull();
    }

    /// <summary>
    /// Updates a raised flag's evidence while preserving its scope, owner and provenance.
    /// </summary>
    [Test]
    public async Task Revise_RaisedContent_ReplacesEvidenceWithoutChangingIdentityOrProvenance()
    {
        // Arrange
        Flag flag = Sut;
        ConcernContentRevision next = Samples.Revision("revision-b");

        // Act
        Flag updated = flag.Revise(next);

        // Assert
        await Assert.That(updated.Id).IsEqualTo(flag.Id);
        await Assert.That(updated.Owner).IsEqualTo(flag.Owner);
        await Assert.That(updated.Repository).IsEqualTo(flag.DraftContentRevisionId.Scope.RepositoryKey);
        await Assert.That(updated.RaisedAt).IsEqualTo(flag.RaisedAt);
        await Assert.That(updated.RaisedBy).IsEqualTo(flag.RaisedBy);
        await Assert.That(updated.Source).IsEqualTo(flag.Source);
        await Assert.That(updated.DraftContentRevision).IsSameReferenceAs(next);
        await Assert.That(flag.DraftContentRevisionId.RevisionId.Value).IsEqualTo("revision-a");
        await Assert.That(flag.Revise(Samples.Revision())).IsSameReferenceAs(flag);
        await Assert.That(() => flag.Revise(Samples.Revision("revision-b", "repository-b"))).ThrowsExactly<InputRuleException>();
        await Assert.That(() => flag.Revise(Samples.Revision(content: Samples.Content("Rewritten")))).ThrowsExactly<InputRuleException>();
    }

    [Test]
    public async Task Accept_ProducesBothLocalStatesAndPinsTheExactReviewedRevision()
    {
        // Arrange
        Flag raised = Sut;
        DateTimeOffset at = Samples.At.AddMinutes(1);

        // Act
        FlagAcceptance result = raised.Accept(new("finding-b"), new("operation-a"), "Decision authority", at);

        // Assert
        await Assert.That(raised.State).IsEqualTo(FlagState.Raised);
        await Assert.That(result.Flag.State).IsEqualTo(FlagState.Accepted);
        await Assert.That(result.Flag.Id).IsEqualTo(raised.Id);
        await Assert.That(result.Flag.Decision!.FindingId).IsEqualTo(new FindingId("finding-b"));
        await Assert.That(result.InitialFinding.Origin.FlagId).IsEqualTo(raised.Id);
        await Assert.That(result.InitialFinding.Owner).IsEqualTo(raised.Owner);
        await Assert.That(result.InitialFinding.InitialContentRevision).IsSameReferenceAs(raised.DraftContentRevision);
        await Assert.That(result.InitialFinding.CurrentContentRevision).IsSameReferenceAs(raised.DraftContentRevision);
        await Assert.That(result.Flag.Decision.AcceptedContentRevisionId).IsEqualTo(raised.DraftContentRevisionId);
        await Assert.That(result.Flag.Decision.DecidedBy).IsEqualTo("Decision authority");
        await Assert.That(result.InitialFinding.CreatedAt).IsEqualTo(at);
    }

    [Test]
    public async Task Accept_IdenticalReplay_PreservesIdentityAndOriginalTimestampOffset()
    {
        // Arrange
        FlagAcceptance result = Sut.Accept(new("finding-a"), new("operation-a"), "authority", Samples.At);
        DateTimeOffset replayTime = Samples.At.ToOffset(TimeSpan.FromHours(-4));

        // Act
        FlagAcceptance replay = result.Flag.Accept(new("finding-a"), new("operation-a"), "authority", replayTime);

        // Assert
        await Assert.That(replay.Flag).IsSameReferenceAs(result.Flag);
        await Assert.That(replay.InitialFinding.Id).IsEqualTo(result.InitialFinding.Id);
        await Assert.That(replay.InitialFinding.CreatedAt.Offset).IsEqualTo(result.InitialFinding.CreatedAt.Offset);
        await Assert.That(replay.Flag.Decision).IsEqualTo(result.Flag.Decision);
    }

    [Test]
    [Arguments("finding-b", "operation-a", "authority", 0)]
    [Arguments("finding-a", "operation-b", "authority", 0)]
    [Arguments("finding-a", "operation-a", "other authority", 0)]
    [Arguments("finding-a", "operation-a", "authority", 1)]
    public async Task Accept_ChangedTerminalReplay_RejectsConflictingDecision(string finding, string operation, string authority, int minutes)
    {
        // Arrange
        Flag accepted = Sut.Accept(new("finding-a"), new("operation-a"), "authority", Samples.At).Flag;

        // Act
        Func<FlagAcceptance> act = () => accepted.Accept(new(finding), new(operation), authority, Samples.At.AddMinutes(minutes));

        // Assert
        await Assert.That(act).ThrowsExactly<InvalidOperationException>();
    }

    [Test]
    public async Task Accept_FindingAdvances_LeavesAcceptedEvidenceUnchanged()
    {
        // Arrange
        FlagAcceptance result = Sut.Accept(new("finding-a"), new("operation-a"), "authority", Samples.At);

        // Act
        Finding updated = result.InitialFinding.Revise(Samples.Revision("revision-b"), Samples.At.AddMinutes(1));

        // Assert
        await Assert.That(result.Flag.Decision!.AcceptedContentRevisionId!.RevisionId.Value).IsEqualTo("revision-a");
        await Assert.That(updated.InitialContentRevisionId.RevisionId.Value).IsEqualTo("revision-a");
        await Assert.That(updated.CurrentContentRevisionId.RevisionId.Value).IsEqualTo("revision-b");
    }

    [Test]
    public async Task Dismiss_IsTerminalRetainsEvidenceAndReplaysOnlyTheSameDecision()
    {
        // Arrange
        Flag raised = Sut;

        // Act
        Flag dismissed = raised.Dismiss(new("dismiss-a"), "authority", Samples.At, "Exact reason");

        // Assert
        await Assert.That(dismissed.State).IsEqualTo(FlagState.Dismissed);
        await Assert.That(dismissed.DraftContentRevision).IsSameReferenceAs(raised.DraftContentRevision);
        await Assert.That(dismissed.Decision!.FindingId).IsNull();
        await Assert.That(dismissed.Decision.AcceptedContentRevisionId).IsNull();
        await Assert.That(dismissed.Decision.Reason).IsEqualTo("Exact reason");
        await Assert.That(dismissed.Dismiss(new("dismiss-a"), "authority", Samples.At, "Exact reason")).IsSameReferenceAs(dismissed);
        await Assert.That(() => dismissed.Dismiss(new("dismiss-a"), "authority", Samples.At, "Other reason")).ThrowsExactly<InvalidOperationException>();
        await Assert.That(() => dismissed.Accept(new("finding-a"), new("accept-a"), "authority", Samples.At)).ThrowsExactly<InvalidOperationException>();
        await Assert.That(() => dismissed.Revise(Samples.Revision("revision-b"))).ThrowsExactly<InvalidOperationException>();
    }

    [Test]
    public async Task AcceptedFlag_RejectsDismissalAndContentEdits()
    {
        // Arrange
        Flag accepted = Sut.Accept(new("finding-a"), new("operation-a"), "authority", Samples.At).Flag;

        // Act
        Func<Flag> act = () => accepted.Dismiss(new("dismiss-a"), "authority", Samples.At);

        // Assert
        await Assert.That(act).ThrowsExactly<InvalidOperationException>();
        await Assert.That(() => accepted.Revise(Samples.Revision("revision-b"))).ThrowsExactly<InvalidOperationException>();
    }

    [Test]
    public async Task Dismiss_WithoutAReason_DoesNotInventAMandatoryReasonPolicy()
    {
        // Arrange

        // Act
        Flag dismissed = Sut.Dismiss(new("dismiss-a"), "authority", Samples.At);

        // Assert
        await Assert.That(dismissed.Decision!.Reason).IsNull();
    }

    /// <summary>
    /// Preserves a raised flag when decision attribution, identity or chronology is invalid.
    /// </summary>
    [Test]
    public async Task Decisions_InvalidInputsOrTime_LeaveRaisedStateUnchanged()
    {
        // Arrange
        Flag flag = Sut;

        // Act
        Func<FlagAcceptance> act = () => flag.Accept(null!, new("operation-a"), "authority", Samples.At);

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentNullException>();
        await Assert.That(() => flag.Accept(new("finding-a"), null!, "authority", Samples.At)).ThrowsExactly<ArgumentNullException>();
        await Assert.That(() => flag.Accept(new("finding-a"), new("operation-a"), " ", Samples.At)).ThrowsExactly<InputRuleException>();
        await Assert.That(() => flag.Accept(new("finding-a"), new("operation-a"), "authority", Samples.At.AddTicks(-1))).ThrowsExactly<ArgumentOutOfRangeException>();
        await Assert.That(() => flag.Dismiss(null!, "authority", Samples.At)).ThrowsExactly<ArgumentNullException>();
        await Assert.That(() => flag.Dismiss(new("operation-a"), " ", Samples.At)).ThrowsExactly<InputRuleException>();
        await Assert.That(() => flag.Dismiss(new("operation-a"), "authority", Samples.At.AddTicks(-1))).ThrowsExactly<ArgumentOutOfRangeException>();
        await Assert.That(flag.State).IsEqualTo(FlagState.Raised);
        await Assert.That(flag.Decision).IsNull();
    }

    /// <summary>
    /// Requires identity, ownership, evidence and attribution when raising a flag.
    /// </summary>
    [Test]
    public async Task Raise_MissingIdentityOwnerContentOrAttribution_IsRejected()
    {
        // Arrange

        // Act
        Func<Flag> act = () => Flag.Raise(null!, new("owner-a"), Samples.Revision(), Samples.At, "raiser", Samples.FlagSource);

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentNullException>();
        await Assert.That(() => Flag.Raise(new("flag-a"), null!, Samples.Revision(), Samples.At, "raiser", Samples.FlagSource)).ThrowsExactly<ArgumentNullException>();
        await Assert.That(() => Flag.Raise(new("flag-a"), new("owner-a"), null!, Samples.At, "raiser", Samples.FlagSource)).ThrowsExactly<ArgumentNullException>();
        await Assert.That(() => Flag.Raise(new("flag-a"), new("owner-a"), Samples.Revision(), Samples.At, " ", Samples.FlagSource)).ThrowsExactly<InputRuleException>();
    }
}
