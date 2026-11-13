using Epic.Workspace.Domain;
using Xunit;

namespace Epic.Domain.Tests;

[Trait("Requirement", "labs-workspace")]
public sealed class GitBranchTests
{
    private static readonly string s_initialSha = new('a', 40);
    private static readonly string s_nextSha = new('b', 40);
    private static readonly DateTimeOffset s_tipDate = new(2026, 11, 3, 13, 0, 0, TimeSpan.FromHours(1));
    private readonly GitRepository _repository = new(Guid.NewGuid(), Guid.NewGuid());

    [Theory]
    [InlineData("MAIN", BranchKind.Main)]
    [InlineData("master", BranchKind.Main)]
    [InlineData("Epic/feature", BranchKind.Epic)]
    [InlineData("feature/xyz", BranchKind.Other)]
    public void AddBranch_PreservesExactNameAndNormalizesTipTime(string name, BranchKind kind)
    {
        GitBranch branch = _repository.AddBranch(name, s_initialSha, s_tipDate);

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
        _repository.AddBranch("main", s_initialSha, s_tipDate);

        Assert.Throws<InvalidOperationException>(() => _repository.AddBranch("main", s_nextSha, s_tipDate));
        Assert.Throws<ArgumentException>(() => _repository.AddBranch("other", new string('z', 40), s_tipDate));
        Assert.Single(_repository.Branches);
        _repository.AddBranch("Main", s_nextSha, s_tipDate);
    }

    [Theory]
    [InlineData(BranchState.Completed)]
    [InlineData(BranchState.Abandoned)]
    public void CloseBranch_RetainsTheLastActiveTip(BranchState terminalState)
    {
        GitBranch branch = _repository.AddBranch("epic/feature", s_initialSha, s_tipDate);
        branch.UpdateTip(s_nextSha, s_tipDate.AddHours(1));
        if (terminalState == BranchState.Completed)
        {
            branch.Complete();
        }
        else
        {
            branch.Abandon();
        }

        Assert.Throws<InvalidOperationException>(() => branch.UpdateTip(s_initialSha, s_tipDate));
        Assert.Equal(terminalState, branch.State);
        Assert.Equal(s_nextSha, branch.TipSha);
        Assert.Equal(13, branch.TipDateUtc.Hour);
        Assert.Same(branch, Assert.Single(_repository.Branches));
    }
}
