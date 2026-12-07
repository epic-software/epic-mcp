using Epic.Workspace.Contracts;

namespace Epic.UnitTests;

[Property("Boundary", "Unit")]
[Property("Requirement", "workspace-access")]
public sealed class WorkspaceAccessTests
{
    private static Func<string?, WorkspaceAccess> Sut => WorkspaceAccess.Parse;

    private static readonly Guid s_first = new("10000000-0000-0000-0000-000000000001");
    private static readonly Guid s_second = new("20000000-0000-0000-0000-000000000002");

    [Test]
    [Arguments(null, false, true, true)]
    [Arguments("", true, false, false)]
    [Arguments("  ", true, false, false)]
    [Arguments("10000000-0000-0000-0000-000000000001", true, true, false)]
    [Arguments(" 10000000-0000-0000-0000-000000000001 , 20000000-0000-0000-0000-000000000002 ", true, true, true)]
    [Arguments("10000000000000000000000000000001,", true, true, false)]
    public async Task Parse_WorkspaceConfiguration_ReturnsExactDecisions(string? configured, bool restricted, bool first, bool second)
    {
        // Arrange

        // Act
        WorkspaceAccess subject = Sut(configured);

        // Assert
        await Assert.That(subject.IsRestricted).IsEqualTo(restricted);
        await Assert.That(subject.Allows(s_first)).IsEqualTo(first);
        await Assert.That(subject.Allows(s_second)).IsEqualTo(second);
        await Assert.That(subject.Workspaces is not null).IsEqualTo(restricted);
    }

    [Test]
    [Arguments("workspace")]
    [Arguments(" , ")]
    [Arguments("10000000-0000-0000-0000-000000000001,workspace")]
    [Arguments("00000000-0000-0000-0000-000000000000")]
    [Arguments("10000000-0000-0000-0000-000000000001;20000000-0000-0000-0000-000000000002")]
    public async Task Parse_InvalidEntry_RejectsTheWholeList(string configured)
    {
        // Arrange

        // Act
        Func<WorkspaceAccess> act = () => Sut(configured);

        // Assert
        ArgumentException error = (await Assert.That(act).ThrowsExactly<ArgumentException>())!;

        await Assert.That(error.Message).Contains(WorkspaceAccess.EnvironmentVariable);
    }

    [Test]
    public async Task Only_CollectionRemainsAnImmutableSnapshot()
    {
        // Arrange
        Guid[] configured = [s_first];
        var subject = WorkspaceAccess.Only(configured);

        // Act
        configured[0] = s_second;
        if (subject.Workspaces is ICollection<Guid> collection)
        {
            await Assert.That(collection.Clear).ThrowsExactly<NotSupportedException>();
        }

        // Assert
        await Assert.That(subject.Workspaces!).IsEquivalentTo([s_first], CollectionOrdering.Any);
        await Assert.That(subject.Allows(s_first)).IsTrue();
        await Assert.That(subject.Allows(s_second)).IsFalse();
    }

    [Test]
    public async Task Only_ExplicitWorkspaces_PermitsNothingElse()
    {
        // Arrange
        var subject = WorkspaceAccess.Only(s_first);

        // Act
        var actual = subject.Allows(s_first);

        // Assert
        await Assert.That(actual).IsTrue();
        await Assert.That(subject.Allows(s_second)).IsFalse();
        await Assert.That(WorkspaceAccess.Only().Allows(s_first)).IsFalse();
        await Assert.That(WorkspaceAccess.Unrestricted.Allows(s_second)).IsTrue();
    }
}
