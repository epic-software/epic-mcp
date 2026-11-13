using Epic.Reviews.Contracts;
using Epic.Testing;
using Xunit;

namespace Epic.Reviews.Tests.Acceptance;

public sealed class DecisionAcceptanceTests
{
    /// <summary>
    /// Acceptance must retain one independently addressable Finding with the reviewed evidence and three distinct actors.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-ACCEPT")]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task DecideAsync_RaisedFlag_CommitsOneFinding()
    {
        await using var scenario = await ReviewsScenario.CreateAsync();
        await scenario.RaiseAsync("accepted");
        scenario.Catalog.MembershipReads.Clear();

        FlagDecisionReceipt receipt = await scenario.DecideAsync("accepted", FlagVerdict.Accepted);

        Assert.Equal("accepted", receipt.FlagId);
        Assert.Equal(FlagVerdict.Accepted, receipt.Verdict);
        Assert.Equal("Decision reviewer", receipt.DecidedBy);
        Assert.Equal(ReviewsScenario.DecidedAt, receipt.DecidedAt);
        Assert.NotNull(receipt.FindingId);
        Assert.NotEqual("accepted", receipt.FindingId);
        Assert.Collection(scenario.Catalog.MembershipReads, read =>
        {
            Assert.Equal(ReviewsScenario.Workspace, read.WorkspaceId);
            Assert.Null(read.OrganizationId);
            Assert.Equal(scenario.Token, read.Token);
        });
        await scenario.RestartAsync();
        await DecisionAssertions.TerminalAsync(scenario, receipt, FlagStatus.Accepted, 1);
        Contracts.FindingDetail detail = Assert.IsType<Contracts.FindingDetail>(await scenario.FindingAsync(receipt.FindingId));
        Assert.Equal("accepted", detail.Summary.SourceFlagId);
        Assert.Equal(ReviewsScenario.Repository, detail.Summary.Scope.RepositoryId);
        Assert.Equal("flag-accepted", detail.InitialRevision.Id);
        Assert.Equal("flag-accepted", detail.CurrentRevision.Id);
        Assert.Equal("Queue drops a request", detail.InitialRevision.Title);
        Assert.Equal("The accepted request is lost.", detail.InitialRevision.Description);
        Assert.Equal("Evidence author", detail.InitialRevision.Evidence.Reporter!.DisplayName);
        Assert.Equal("Flag raiser", detail.Summary.RaisedBy!.Name);
        Assert.Equal(ReviewsScenario.RaisedAt, detail.Summary.RaisedBy.RaisedAt);
        Assert.Equal(ReviewsScenario.DecidedAt, detail.Summary.CreatedAt);
    }

    /// <summary>
    /// A retry after provider recreation must return the first receipt rather than apply the new actor or clock.
    /// </summary>
    /// <param name="verdict">Each production terminal verdict.</param>
    /// <param name="status">Its independently specified persisted status.</param>
    /// <param name="findingCount">The required number of established Findings, zero or one.</param>
    [Theory]
    [MemberData(nameof(VerdictCases.Terminal), MemberType = typeof(VerdictCases))]
    [EpicRequirement("BR-REVIEW-REPLAY")]
    public async Task DecideAsync_IdenticalVerdictAfterRestart_ReturnsOriginalReceipt(FlagVerdict verdict, FlagStatus status, int findingCount)
    {
        await using var scenario = await ReviewsScenario.CreateAsync();
        await scenario.RaiseAsync("replayed");
        FlagDecisionReceipt original = await scenario.DecideAsync("replayed", verdict);
        scenario.Clock.Now = ReviewsScenario.DecidedAt.AddDays(2);
        await scenario.RestartAsync();

        FlagDecisionReceipt replay = await scenario.DecideAsync("replayed", verdict, "Retry reviewer");

        Assert.Equal(original, replay);
        Assert.Equal("Decision reviewer", replay.DecidedBy);
        Assert.Equal(ReviewsScenario.DecidedAt, replay.DecidedAt);
        await DecisionAssertions.TerminalAsync(scenario, replay, status, findingCount);
    }

    /// <summary>
    /// The opposite verdict must report a conflict and preserve the original decision and Finding inventory.
    /// </summary>
    /// <param name="original">The committed verdict.</param>
    /// <param name="opposite">The conflicting request.</param>
    /// <param name="status">The original retained status.</param>
    /// <param name="findingCount">The original Finding count.</param>
    [Theory]
    [MemberData(nameof(VerdictCases.Conflicting), MemberType = typeof(VerdictCases))]
    [EpicRequirement("BR-REVIEW-TERMINAL")]
    public async Task DecideAsync_OppositeTerminalVerdict_PreservesCommittedDecision(FlagVerdict original, FlagVerdict opposite, FlagStatus status, int findingCount)
    {
        await using var scenario = await ReviewsScenario.CreateAsync();
        await scenario.RaiseAsync("terminal");
        FlagDecisionReceipt retained = await scenario.DecideAsync("terminal", original);

        FlagDecisionConflictException error = await Assert.ThrowsAsync<FlagDecisionConflictException>(() => scenario.DecideAsync("terminal", opposite));

        Assert.Contains("'terminal'", error.Message, StringComparison.Ordinal);
        await scenario.RestartAsync();
        await DecisionAssertions.TerminalAsync(scenario, retained, status, findingCount);
        Assert.Equal("flag-terminal", (await scenario.FlagAsync("terminal"))!.Revision.Id);
    }

    public static TheoryData<Guid, string> UnavailableFlags => new()
    {
        { ReviewsScenario.ForeignWorkspace, "scoped" },
        { ReviewsScenario.Workspace, "missing" }
    };

    /// <summary>
    /// A missing or foreign Flag must not admit a decision or produce a Finding.
    /// </summary>
    /// <param name="workspace">The selected known workspace.</param>
    /// <param name="id">An existing foreign Flag or an absent identity.</param>
    [Theory]
    [MemberData(nameof(UnavailableFlags))]
    [EpicRequirement("BR-REVIEW-SCOPE")]
    public async Task DecideAsync_UnavailableFlag_RejectsWithoutWrites(Guid workspace, string id)
    {
        await using var scenario = await ReviewsScenario.CreateAsync();
        await scenario.RaiseAsync("scoped");

        FlagNotFoundException error = await Assert.ThrowsAsync<FlagNotFoundException>(() =>
            scenario.DecideAsync(id, FlagVerdict.Accepted, workspace: workspace));

        Assert.Contains("'" + id + "'", error.Message, StringComparison.Ordinal);
        await scenario.RestartAsync();
        await DecisionAssertions.RaisedAsync(scenario, "scoped", "flag-scoped");
    }

    /// <summary>
    /// Detail reads must not reveal a missing Flag or a Flag outside the selected workspace.
    /// </summary>
    /// <param name="workspace">The selected known workspace.</param>
    /// <param name="id">The Flag identity whose visibility is tested.</param>
    [Theory]
    [MemberData(nameof(UnavailableFlags))]
    [EpicRequirement("BR-REVIEW-SCOPE")]
    public async Task FindFlagAsync_UnavailableFlag_ReturnsNull(Guid workspace, string id)
    {
        await using var scenario = await ReviewsScenario.CreateAsync();
        await scenario.RaiseAsync("scoped");

        FlagDetail? result = await scenario.FlagAsync(id, workspace);

        Assert.Null(result);
    }

    /// <summary>
    /// Acceptance must not make its resulting Finding visible through another workspace.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-SCOPE")]
    public async Task FindFindingAsync_ForeignWorkspace_ReturnsNull()
    {
        await using var scenario = await ReviewsScenario.CreateAsync();
        await scenario.RaiseAsync("scoped");
        FlagDecisionReceipt retained = await scenario.DecideAsync("scoped", FlagVerdict.Accepted);

        Contracts.FindingDetail? result = await scenario.FindingAsync(retained.FindingId!, ReviewsScenario.ForeignWorkspace);

        Assert.Null(result);
    }
}
