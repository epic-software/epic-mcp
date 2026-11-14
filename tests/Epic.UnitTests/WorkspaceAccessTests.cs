using Epic.Workspace.Contracts;
using Xunit;

namespace Epic.UnitTests;

[Trait("Boundary", "Unit")]
[Trait("Requirement", "workspace-access")]
public sealed class WorkspaceAccessTests
{
    private static readonly Guid s_first = new("10000000-0000-0000-0000-000000000001");
    private static readonly Guid s_second = new("20000000-0000-0000-0000-000000000002");

    [Theory]
    [InlineData(null, false, true, true)]
    [InlineData("", true, false, false)]
    [InlineData("  ", true, false, false)]
    [InlineData("10000000-0000-0000-0000-000000000001", true, true, false)]
    [InlineData(" 10000000-0000-0000-0000-000000000001 , 20000000-0000-0000-0000-000000000002 ", true, true, true)]
    [InlineData("10000000000000000000000000000001,", true, true, false)]
    public void Parse_WorkspaceConfiguration_ReturnsExactDecisions(string? configured, bool restricted, bool first, bool second)
    {
        WorkspaceAccess subject = WorkspaceAccess.Parse(configured);

        Assert.Equal(restricted, subject.IsRestricted);
        Assert.Equal(first, subject.Allows(s_first));
        Assert.Equal(second, subject.Allows(s_second));
        Assert.Equal(restricted, subject.Workspaces is not null);
    }

    [Theory]
    [InlineData("workspace")]
    [InlineData("10000000-0000-0000-0000-000000000001,workspace")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("10000000-0000-0000-0000-000000000001;20000000-0000-0000-0000-000000000002")]
    public void Parse_InvalidEntry_RejectsTheWholeList(string configured)
    {
        ArgumentException error = Assert.Throws<ArgumentException>(() => WorkspaceAccess.Parse(configured));

        Assert.Contains(WorkspaceAccess.EnvironmentVariable, error.Message);
    }

    [Fact]
    public void Only_ExplicitWorkspaces_PermitsNothingElse()
    {
        WorkspaceAccess subject = WorkspaceAccess.Only(s_first);

        Assert.True(subject.Allows(s_first));
        Assert.False(subject.Allows(s_second));
        Assert.False(WorkspaceAccess.Only().Allows(s_first));
        Assert.True(WorkspaceAccess.Unrestricted.Allows(s_second));
    }
}
