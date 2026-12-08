using Epic.Workspace.Domain;

namespace Epic.Domain.Tests;

[Property("Requirement", "workspace-folder")]
public sealed class WorkspaceLayoutTests
{
    private static WorkspaceLayout Sut => WorkspaceLayout.Create(Folder);

    // The rule reads only the text, so the drive does not have to exist.
    private static string Root => OperatingSystem.IsWindows() ? @"C:\" : "/";

    private static char Separator => Path.DirectorySeparatorChar;

    private static string Folder => $"{Root}work{Separator}lab";

    private static string Below(string relative) => $"{Root}work{Separator}{relative.Replace('/', Separator)}";

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments(" ")]
    [Arguments("lab")]
    [Arguments("../lab")]
    [Arguments(@"\\server\share\lab")]
    [Arguments("//server/share/lab")]
    [Arguments(@"\\server@SSL\DavWWWRoot\lab")]
    [Arguments(@"\\?\C:\lab")]
    [Arguments(@"\\.\pipe\lab")]
    public async Task TryCreate_RelativeRemoteOrDevicePath_ReturnsNull(string? folder)
    {
        // Arrange

        // Act
        var actual = WorkspaceLayout.TryCreate(folder);

        // Assert
        await Assert.That(actual).IsNull();
    }

    [Test]
    public async Task TryCreate_FilesystemRoot_ReturnsNull()
    {
        // Arrange
        string stepsBackToTheRoot = $"{Folder}{Separator}..{Separator}..";

        // Act
        var actual = WorkspaceLayout.TryCreate(Root);

        // Assert
        await Assert.That(actual).IsNull();
        await Assert.That(WorkspaceLayout.TryCreate(stepsBackToTheRoot)).IsNull();
    }

    [Test]
    public async Task TryCreate_FolderLongerThan150Characters_ReturnsNull()
    {
        // Arrange
        string longest = Root + new string('a', WorkspaceLayout.MaxFolderLength - Root.Length);

        // Act
        var actual = WorkspaceLayout.TryCreate(longest + "a");

        // Assert
        await Assert.That(longest.Length).IsEqualTo(150);
        await Assert.That(actual).IsNull();
        await Assert.That(WorkspaceLayout.TryCreate(longest)!.Folder).IsEqualTo(longest);
    }

    [Test]
    public async Task TryCreate_FolderWithAControlCharacter_ReturnsNull()
    {
        // Arrange
        string folder = $"{Folder}\nsecond line";

        // Act
        var actual = WorkspaceLayout.TryCreate(folder);

        // Assert
        await Assert.That(actual).IsNull();
    }

    [Test]
    public async Task TryCreate_WindowsPathForms_AcceptsOnlyAFolderBelowADriveRoot()
    {
        // Arrange
        Skip.Unless(OperatingSystem.IsWindows(), "Drive letters, stream names and forbidden filename characters exist only on Windows.");

        // Act
        var actual = WorkspaceLayout.TryCreate("C:/work/lab/");

        // Assert
        await Assert.That(actual!.Folder).IsEqualTo(@"C:\work\lab");
        await Assert.That(WorkspaceLayout.TryCreate("C:lab")).IsNull();
        await Assert.That(WorkspaceLayout.TryCreate(@"\work\lab")).IsNull();
        await Assert.That(WorkspaceLayout.TryCreate(@"C:\work\lab:stream")).IsNull();
        await Assert.That(WorkspaceLayout.TryCreate(@"C:\work\la*b")).IsNull();
    }

    [Test]
    public async Task Create_RelativeSegmentsAndTrailingSeparator_KeepsTheNormalizedFolder()
    {
        // Arrange
        string typed = $"{Folder}{Separator}.{Separator}inner{Separator}..{Separator}";

        // Act
        var actual = WorkspaceLayout.Create(typed);

        // Assert
        await Assert.That(actual.Folder).IsEqualTo(Folder);
    }

    [Test]
    public async Task Create_TextThatIsNoWorkspaceFolder_Throws()
    {
        // Arrange

        // Act
        Func<WorkspaceLayout> act = () => WorkspaceLayout.Create("lab");

        // Assert
        await Assert.That(act).ThrowsExactly<WorkspaceRuleException>();
    }

    [Test]
    public async Task Paths_ReposWorktreesAndBothCheckouts_AreComposedBelowTheFolder()
    {
        // Arrange
        WorkspaceLayout layout = Sut;

        // Act
        string actual = layout.MainCheckoutPath("api");

        // Assert
        await Assert.That(actual).IsEqualTo($"{Folder}{Separator}repos{Separator}api");
        await Assert.That(layout.ReposPath()).IsEqualTo($"{Folder}{Separator}repos");
        await Assert.That(layout.WorktreesPath()).IsEqualTo($"{Folder}{Separator}worktrees");
        await Assert.That(layout.WorktreePath("api", "feature-login")).IsEqualTo($"{Folder}{Separator}worktrees{Separator}api{Separator}feature-login");
    }

    [Test]
    public async Task CloneStagingPath_OperationId_IsAHiddenFolderInReposNamedAfterTheOperation()
    {
        // Arrange
        WorkspaceLayout layout = Sut;
        var operationId = Guid.NewGuid();

        // Act
        string actual = layout.CloneStagingPath(operationId);

        // Assert
        await Assert.That(actual).IsEqualTo($"{Folder}{Separator}repos{Separator}.epic-clone-{operationId:N}");
        await Assert.That(Path.GetDirectoryName(actual)).IsEqualTo(layout.ReposPath());
        await Assert.That(layout.CloneStagingPath(Guid.NewGuid())).IsNotEqualTo(actual);
    }

    [Test]
    [Arguments("")]
    [Arguments("..")]
    [Arguments("nested/api")]
    [Arguments(@"..\..\outside")]
    [Arguments("CON")]
    [Arguments("api.")]
    public async Task Paths_NameThatIsNoDirectoryName_Throw(string name)
    {
        // Arrange
        WorkspaceLayout layout = Sut;

        // Act
        Func<string> act = () => layout.MainCheckoutPath(name);

        // Assert
        await Assert.That(act).ThrowsExactly<WorkspaceRuleException>();
        await Assert.That(() => layout.WorktreePath(name, "feature-login")).ThrowsExactly<WorkspaceRuleException>();
        await Assert.That(() => layout.WorktreePath("api", name)).ThrowsExactly<WorkspaceRuleException>();
        await Assert.That(WorkspaceLayout.IsDirectoryName(name)).IsFalse();
    }

    [Test]
    [Arguments("lab", "lab", true)]
    [Arguments("lab", "lab/inner", true)]
    [Arguments("lab/inner/deep", "lab", true)]
    [Arguments("lab", "lab2", false)]
    [Arguments("lab", "other", false)]
    public async Task Overlaps_SameInsideOrAround_IsTrueAndASiblingIsNot(string first, string second, bool expected)
    {
        // Arrange
        var layout = WorkspaceLayout.Create(Below(first));
        var other = WorkspaceLayout.Create(Below(second));

        // Act
        bool actual = layout.Overlaps(other);

        // Assert
        await Assert.That(actual).IsEqualTo(expected);
        await Assert.That(other.Overlaps(layout)).IsEqualTo(expected);
    }

    [Test]
    public async Task Overlaps_LetterCase_FollowsTheHost()
    {
        // Arrange
        var layout = WorkspaceLayout.Create(Below("lab"));
        var other = WorkspaceLayout.Create(Below("LAB/inner"));

        // Act
        bool actual = layout.Overlaps(other);

        // Assert
        await Assert.That(actual).IsEqualTo(OperatingSystem.IsWindows());
    }

    [Test]
    [Arguments("feature/login", "feature-login")]
    [Arguments("bugfix/EPIC-12_fix.v2", "bugfix-EPIC-12_fix.v2")]
    [Arguments("users/sam/try it", "users-sam-try-it")]
    [Arguments("-/leading//and--trailing/.", "leading-and-trailing")]
    [Arguments(".hidden", "hidden")]
    [Arguments("con", "branch-con")]
    [Arguments("nul.fix", "branch-nul.fix")]
    [Arguments("\u529f\u80fd", "branch")]
    public async Task WorktreeName_BranchName_BecomesOnePortableDirectoryName(string branchName, string expected)
    {
        // Arrange

        // Act
        string actual = WorkspaceLayout.WorktreeName(branchName);

        // Assert
        await Assert.That(actual).IsEqualTo(expected);
        await Assert.That(WorkspaceLayout.IsDirectoryName(actual)).IsTrue();
    }

    [Test]
    public async Task WorktreeName_LongBranchName_IsCutTo80CharactersWithoutATrailingHyphen()
    {
        // Arrange
        string start = "feature/" + new string('a', 71);
        string branchName = $"{start}/{new string('b', 100)}";

        // Act
        string actual = WorkspaceLayout.WorktreeName(branchName);

        // Assert
        await Assert.That(actual).IsEqualTo("feature-" + new string('a', 71));
        await Assert.That(WorkspaceLayout.WorktreeName(new string('c', 200)).Length).IsEqualTo(80);
    }

    [Test]
    [Arguments("")]
    [Arguments(" ")]
    public async Task WorktreeName_BlankBranchName_Throws(string branchName)
    {
        // Arrange

        // Act
        Func<string> act = () => WorkspaceLayout.WorktreeName(branchName);

        // Assert
        await Assert.That(act).ThrowsExactly<WorkspaceRuleException>();
    }
}
