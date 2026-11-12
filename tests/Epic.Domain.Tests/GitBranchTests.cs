using Epic.Labs.Workspace.Domain;
using Xunit;

namespace Epic.Domain.Tests;

[Trait("Requirement", "labs-workspace")]
public sealed class GitBranchTests
{
    private static readonly string InitialSha = new('a', 40);
    private static readonly string NextSha = new('b', 40);
    private static readonly DateTimeOffset TipDate = new(2026, 11, 3, 13, 0, 0, TimeSpan.FromHours(1));
    private readonly GitRepository _repository = new(Guid.NewGuid(), Guid.NewGuid());

    [Theory]
    [InlineData("MAIN", BranchKind.Main)]
    [InlineData("master", BranchKind.Main)]
    [InlineData("Epic/feature", BranchKind.Epic)]
    [InlineData("feature/xyz", BranchKind.Other)]
    public void AddBranch_PreservesExactNameAndNormalizesTipTime(string name, BranchKind kind)
    {
        var branch = _repository.AddBranch(name, InitialSha, TipDate);

        Assert.Same(branch, Assert.Single(_repository.Branches));
        Assert.Equal(_repository.Id, branch.GitRepositoryId);
        Assert.Equal(name, branch.Name);
        Assert.Equal(kind, branch.Kind);
        Assert.Equal(BranchState.Active, branch.State);
        Assert.Equal(12, branch.TipDateUtc.Hour);
        Assert.Equal(TimeSpan.Zero, branch.TipDateUtc.Offset);
    }

    [Fact]
    public void AddBranch_RejectsExactDuplicatesAndInvalidTips()
    {
        _repository.AddBranch("main", InitialSha, TipDate);

        Assert.Throws<InvalidOperationException>(() => _repository.AddBranch("main", NextSha, TipDate));
        Assert.Throws<ArgumentException>(() => _repository.AddBranch("other", new string('z', 40), TipDate));
        Assert.Single(_repository.Branches);
        _repository.AddBranch("Main", NextSha, TipDate);
    }

    [Theory]
    [InlineData(BranchState.Completed)]
    [InlineData(BranchState.Abandoned)]
    public void CloseBranch_RetainsTheLastActiveTip(BranchState terminalState)
    {
        var branch = _repository.AddBranch("epic/feature", InitialSha, TipDate);
        branch.UpdateTip(NextSha, TipDate.AddHours(1));
        if (terminalState == BranchState.Completed)
            branch.Complete();
        else
            branch.Abandon();

        Assert.Throws<InvalidOperationException>(() => branch.UpdateTip(InitialSha, TipDate));
        Assert.Equal(terminalState, branch.State);
        Assert.Equal(NextSha, branch.TipSha);
        Assert.Equal(13, branch.TipDateUtc.Hour);
        Assert.Same(branch, Assert.Single(_repository.Branches));
    }
}
