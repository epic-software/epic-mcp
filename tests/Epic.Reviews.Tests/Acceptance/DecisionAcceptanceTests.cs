using Epic.Reviews.Contracts;
using Epic.Testing;

namespace Epic.Reviews.Tests.Acceptance;

public sealed class DecisionAcceptanceTests
{
    private static Task<ReviewsScenario> Sut => ReviewsScenario.CreateAsync();

    /// <summary>
    /// Acceptance must retain one independently addressable Finding with the reviewed evidence and three distinct actors.
    /// </summary>
    /// <remarks>
    /// <para>Given the persisted <c>accepted</c> Flag, an Accepted request uses the default reviewer and fixed
    /// decision time. The membership read must use the exact selected workspace, no organization override and the
    /// scenario token.</para>
    /// <para>After provider recreation, the receipt and persisted Flag/Finding must agree on the distinct Finding
    /// identity, source Flag, reviewed revision and repository. Evidence author, Flag raiser and decision reviewer
    /// remain separate; raising and creation times are checked against their respective fixture clocks.</para>
    /// </remarks>
    [Test]
    [EpicRequirement("BR-REVIEW-ACCEPT")]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task DecideAsync_RaisedFlag_CommitsOneFinding()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        await scenario.RaiseAsync("accepted");
        scenario.Catalog.MembershipReads.Clear();

        // Act
        FlagDecisionReceipt receipt = await scenario.DecideAsync("accepted", FlagVerdict.Accepted);

        // Assert
        await Assert.That(receipt.FlagId).IsEqualTo("accepted");
        await Assert.That(receipt.Verdict).IsEqualTo(FlagVerdict.Accepted);
        await Assert.That(receipt.DecidedBy).IsEqualTo("Decision reviewer");
        await Assert.That(receipt.DecidedAt).IsEqualTo(ReviewsScenario.DecidedAt);
        await Assert.That(receipt.FindingId).IsNotNull();
        await Assert.That(receipt.FindingId).IsNotEqualTo("accepted");
        await Assert.That(scenario.Catalog.MembershipReads.Count).IsEqualTo(2);
        foreach ((Guid WorkspaceId, Guid? OrganizationId, CancellationToken Token) read in scenario.Catalog.MembershipReads)
        {
            await Assert.That(read.WorkspaceId).IsEqualTo(ReviewsScenario.Workspace);
            await Assert.That(read.OrganizationId).IsNull();
            await Assert.That(read.Token).IsEqualTo(scenario.Token);
        }
        await scenario.RestartAsync();
        await DecisionAssertions.TerminalAsync(scenario, receipt, FlagStatus.Accepted, 1);
        Contracts.FindingDetail detail = (await Assert.That(await scenario.FindingAsync(receipt.FindingId)).IsTypeOf<Contracts.FindingDetail>())!;
        await Assert.That(detail.Summary.SourceFlagId).IsEqualTo("accepted");
        await Assert.That(detail.Summary.Scope.RepositoryId).IsEqualTo(ReviewsScenario.Repository);
        await Assert.That(detail.InitialRevision.Id).IsEqualTo("flag-accepted");
        await Assert.That(detail.CurrentRevision.Id).IsEqualTo("flag-accepted");
        await Assert.That(detail.InitialRevision.Title).IsEqualTo("Queue drops a request");
        await Assert.That(detail.InitialRevision.Description).IsEqualTo("The accepted request is lost.");
        await Assert.That(detail.InitialRevision.Evidence.Reporter!.DisplayName).IsEqualTo("Evidence author");
        await Assert.That(detail.Summary.RaisedBy!.Name).IsEqualTo("Flag raiser");
        await Assert.That(detail.Summary.RaisedBy.RaisedAt).IsEqualTo(ReviewsScenario.RaisedAt);
        await Assert.That(detail.Summary.CreatedAt).IsEqualTo(ReviewsScenario.DecidedAt);
    }

    /// <summary>
    /// A retry after provider recreation must return the first receipt rather than apply the new actor or clock.
    /// </summary>
    /// <param name="verdict">Each production terminal verdict.</param>
    /// <param name="status">Its independently specified persisted status.</param>
    /// <param name="findingCount">The required number of established Findings, zero or one.</param>
    /// <remarks>
    /// <para>Given an already committed verdict, advance the clock, recreate the provider and retry that verdict as
    /// <c>Retry reviewer</c>. The entire returned receipt must equal the original, including the first reviewer and
    /// decision time.</para>
    /// <para>The durable terminal status and Finding inventory must match the independent theory expectations. Both
    /// defined verdicts are supplied by <see cref="VerdictCases.Terminal"/>; a later caller cannot rewrite original
    /// decision attribution.</para>
    /// </remarks>
    [Test]
    [MethodDataSource(typeof(VerdictCases), nameof(VerdictCases.Terminal))]
    [EpicRequirement("BR-REVIEW-REPLAY")]
    public async Task DecideAsync_IdenticalVerdictAfterRestart_ReturnsOriginalReceipt(FlagVerdict verdict, FlagStatus status, int findingCount)
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        await scenario.RaiseAsync("replayed");
        FlagDecisionReceipt original = await scenario.DecideAsync("replayed", verdict);
        scenario.Clock.Now = ReviewsScenario.DecidedAt.AddDays(2);
        await scenario.RestartAsync();

        // Act
        FlagDecisionReceipt replay = await scenario.DecideAsync("replayed", verdict, "Retry reviewer");

        // Assert
        await Assert.That(replay).IsEqualTo(original);
        await Assert.That(replay.DecidedBy).IsEqualTo("Decision reviewer");
        await Assert.That(replay.DecidedAt).IsEqualTo(ReviewsScenario.DecidedAt);
        await DecisionAssertions.TerminalAsync(scenario, replay, status, findingCount);
    }

    /// <summary>
    /// The opposite verdict must report a conflict and preserve the original decision and Finding inventory.
    /// </summary>
    /// <param name="original">The committed verdict.</param>
    /// <param name="opposite">The conflicting request.</param>
    /// <param name="status">The original retained status.</param>
    /// <param name="findingCount">The original Finding count.</param>
    /// <remarks>
    /// <para>Given a committed terminal receipt, request the opposing verdict. The command must throw
    /// <c>FlagDecisionConflictException</c> with the terminal Flag identity in its diagnostic.</para>
    /// <para>A fresh provider must retain the original receipt, status, Finding count and evidence revision. The
    /// rows exercise both Accepted-to-Dismissed and Dismissed-to-Accepted conflicts.</para>
    /// </remarks>
    [Test]
    [MethodDataSource(typeof(VerdictCases), nameof(VerdictCases.Conflicting))]
    [EpicRequirement("BR-REVIEW-TERMINAL")]
    public async Task DecideAsync_OppositeTerminalVerdict_PreservesCommittedDecision(FlagVerdict original, FlagVerdict opposite, FlagStatus status, int findingCount)
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        await scenario.RaiseAsync("terminal");
        FlagDecisionReceipt retained = await scenario.DecideAsync("terminal", original);

        // Act
        Func<Task> act = () => scenario.DecideAsync("terminal", opposite);

        // Assert
        FlagDecisionConflictException error = (await Assert.That(act).ThrowsExactly<FlagDecisionConflictException>())!;

        await Assert.That(error.Message).Contains("'terminal'", StringComparison.Ordinal);
        await scenario.RestartAsync();
        await DecisionAssertions.TerminalAsync(scenario, retained, status, findingCount);
        await Assert.That((await scenario.FlagAsync("terminal"))!.Revision.Id).IsEqualTo("flag-terminal");
    }

    /// <summary>
    /// Separates a known Flag in the foreign workspace from a missing Flag in the owning workspace.
    /// </summary>
    /// <value>Rows contain selected workspace and requested Flag identity; both combinations are unavailable to that scope.</value>
    public static IEnumerable<(Guid, string)> UnavailableFlags() =>
    [
        (ReviewsScenario.ForeignWorkspace, "scoped"),
        (ReviewsScenario.Workspace, "missing")
    ];

    /// <summary>
    /// A missing or foreign Flag must not admit a decision or produce a Finding.
    /// </summary>
    /// <param name="workspace">The selected known workspace.</param>
    /// <param name="id">An existing foreign Flag or an absent identity.</param>
    /// <remarks>
    /// <para>Given the owning workspace contains Raised <c>scoped</c>, one row requests it through the foreign
    /// workspace and the other requests <c>missing</c> through the owner.</para>
    /// <para>The command must throw <c>FlagNotFoundException</c> naming the requested identity. Recreating the
    /// provider must leave the owner's Flag Raised with its original revision, no decision and no Finding.</para>
    /// </remarks>
    [Test]
    [MethodDataSource(nameof(UnavailableFlags))]
    [EpicRequirement("BR-REVIEW-SCOPE")]
    public async Task DecideAsync_UnavailableFlag_RejectsWithoutWrites(Guid workspace, string id)
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        await scenario.RaiseAsync("scoped");

        // Act
        Func<Task> act = () =>
            scenario.DecideAsync(id, FlagVerdict.Accepted, workspace: workspace);

        // Assert
        FlagNotFoundException error = (await Assert.That(act).ThrowsExactly<FlagNotFoundException>())!;

        await Assert.That(error.Message).Contains("'" + id + "'", StringComparison.Ordinal);
        await scenario.RestartAsync();
        await DecisionAssertions.RaisedAsync(scenario, "scoped", "flag-scoped");
    }

    /// <summary>
    /// Detail reads must not reveal a missing Flag or a Flag outside the selected workspace.
    /// </summary>
    /// <param name="workspace">The selected known workspace.</param>
    /// <param name="id">The Flag identity whose visibility is tested.</param>
    /// <remarks>
    /// <para>Given a retained <c>scoped</c> Flag, query the foreign-workspace/known-identity or
    /// owning-workspace/missing-identity combination from <see cref="UnavailableFlags"/>.</para>
    /// <para>The public detail result must be null in both cases. This pins visibility semantics; the
    /// decision-rejection companion case checks that a rejected command does not write state.</para>
    /// </remarks>
    [Test]
    [MethodDataSource(nameof(UnavailableFlags))]
    [EpicRequirement("BR-REVIEW-SCOPE")]
    public async Task FindFlagAsync_UnavailableFlag_ReturnsNull(Guid workspace, string id)
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        await scenario.RaiseAsync("scoped");

        // Act
        FlagDetail? result = await scenario.FlagAsync(id, workspace);

        // Assert
        await Assert.That(result).IsNull();
    }

    /// <summary>
    /// Acceptance must not make its resulting Finding visible through another workspace.
    /// </summary>
    /// <remarks>
    /// <para>Given acceptance has established a Finding in the owning workspace, use its real returned identity for
    /// a detail read through the foreign workspace.</para>
    /// <para>The public detail result must be null. Setup creates a real Finding, so an empty result cannot pass
    /// merely because no Finding was ever registered.</para>
    /// </remarks>
    [Test]
    [EpicRequirement("BR-REVIEW-SCOPE")]
    public async Task FindFindingAsync_ForeignWorkspace_ReturnsNull()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        await scenario.RaiseAsync("scoped");
        FlagDecisionReceipt retained = await scenario.DecideAsync("scoped", FlagVerdict.Accepted);

        // Act
        Contracts.FindingDetail? result = await scenario.FindingAsync(retained.FindingId!, ReviewsScenario.ForeignWorkspace);

        // Assert
        await Assert.That(result).IsNull();
    }
}
