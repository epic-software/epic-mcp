using Epic.Workspace.Domain;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.Domain.Tests;

[Property("Requirement", "workspace-domain")]
public sealed class WorkspaceRestoreTests
{
    // The rules read only the text, so the drive does not have to exist.
    private static string Folder => OperatingSystem.IsWindows() ? @"C:\work\lab" : "/work/lab";

    private static string ExternalLocal => OperatingSystem.IsWindows() ? @"C:\elsewhere\billing" : "/elsewhere/billing";

    private const string UncPath = @"\\server\share\billing";

    private readonly Guid _organizationId = Guid.NewGuid();

    [Test]
    public async Task PlacementRestore_NullPath_IsManaged()
    {
        // Arrange

        // Act
        var actual = CheckoutPlacement.Restore(null);

        // Assert
        await Assert.That(actual).IsSameReferenceAs(CheckoutPlacement.Managed);
        await Assert.That(actual.IsManaged).IsTrue();
    }

    [Test]
    public async Task PlacementRestore_PathThatExternalRefuses_KeepsTheTextUnjudged()
    {
        // Arrange
        Func<CheckoutPlacement> external = () => CheckoutPlacement.External(UncPath);

        // Act
        var actual = CheckoutPlacement.Restore(UncPath);

        // Assert
        await Assert.That(external).ThrowsExactly<WorkspaceRuleException>();
        await Assert.That(actual.IsManaged).IsFalse();
        await Assert.That(actual.ExternalPath).IsEqualTo(UncPath);
        await Assert.That(CheckoutPlacement.Restore(ExternalLocal)).IsEqualTo(CheckoutPlacement.External(ExternalLocal));
    }

    [Test]
    public async Task Restore_ValidFolder_HasALayoutAndAUsableFolder()
    {
        // Arrange
        var id = Guid.NewGuid();

        // Act
        var actual = WorkspaceAggregate.Restore(id, _organizationId, "lab", "Lab", Folder);

        // Assert
        await Assert.That(actual.Id).IsEqualTo(id);
        await Assert.That(actual.OrganizationId).IsEqualTo(_organizationId);
        await Assert.That(actual.Code).IsEqualTo("lab");
        await Assert.That(actual.Name).IsEqualTo("Lab");
        await Assert.That(actual.Folder).IsEqualTo(Folder);
        await Assert.That(actual.Layout).IsEqualTo(WorkspaceLayout.Create(Folder));
        await Assert.That(actual.HasUnusableFolder).IsFalse();
        await Assert.That(actual.Repositories).IsEmpty();
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments("   ")]
    public async Task Restore_NoStoredFolder_HasNoLayoutAndNoUnusableFolder(string? folder)
    {
        // Arrange

        // Act
        WorkspaceAggregate actual = Restore(folder);

        // Assert
        await Assert.That(actual.Layout).IsNull();
        await Assert.That(actual.Folder).IsNull();
        await Assert.That(actual.HasUnusableFolder).IsFalse();
    }

    [Test]
    [Arguments(@"work\lab")]
    [Arguments("work/lab")]
    [Arguments(@"\\server\share\lab")]
    [Arguments("//server/share/lab")]
    public async Task Restore_StoredFolderFailsTheFolderRule_HasNoLayoutAndAnUnusableFolder(string folder)
    {
        // Arrange

        // Act
        WorkspaceAggregate actual = Restore(folder);

        // Assert
        await Assert.That(actual.Layout).IsNull();
        await Assert.That(actual.Folder).IsNull();
        await Assert.That(actual.HasUnusableFolder).IsTrue();
    }

    [Test]
    public async Task ChooseFolder_UnusableFolder_EndsTheUnusableState()
    {
        // Arrange
        WorkspaceAggregate workspace = Restore(UncPath);

        // Act
        workspace.ChooseFolder(Folder);

        // Assert
        await Assert.That(workspace.HasUnusableFolder).IsFalse();
        await Assert.That(workspace.Folder).IsEqualTo(Folder);
    }

    [Test]
    public async Task ClearFolder_UnusableFolder_EndsTheUnusableState()
    {
        // Arrange
        WorkspaceAggregate workspace = Restore("work/lab");

        // Act
        workspace.ClearFolder();

        // Assert
        await Assert.That(workspace.HasUnusableFolder).IsFalse();
        await Assert.That(workspace.Layout).IsNull();
    }

    [Test]
    public async Task RestoreAssignment_RetainedAssignment_SetsBothSides()
    {
        // Arrange
        WorkspaceAggregate workspace = Restore(Folder);
        GitRepository repository = NewRepository();
        var placement = CheckoutPlacement.Restore(ExternalLocal);

        // Act
        WorkspaceRepository actual = workspace.RestoreAssignment(repository, "billing", placement);

        // Assert
        await Assert.That(actual.WorkspaceId).IsEqualTo(workspace.Id);
        await Assert.That(actual.RepositoryId).IsEqualTo(repository.Id);
        await Assert.That(actual.CheckoutName).IsEqualTo("billing");
        await Assert.That(actual.Placement).IsEqualTo(placement);
        await Assert.That(repository.Assignment).IsSameReferenceAs(actual);
        await Assert.That(workspace.Repositories.Single()).IsSameReferenceAs(actual);
        await Assert.That(workspace.FindAssignment(repository.Id)).IsSameReferenceAs(actual);
    }

    [Test]
    public async Task RestoreAssignment_NameAnOlderRuleAdmittedOrADuplicateName_LoadsWithoutJudging()
    {
        // Arrange
        WorkspaceAggregate workspace = Restore(Folder);
        GitRepository nested = NewRepository();
        GitRepository first = NewRepository();
        GitRepository second = NewRepository();

        // Act
        WorkspaceRepository actual = workspace.RestoreAssignment(nested, "nested/repo", CheckoutPlacement.Managed);

        // Assert
        await Assert.That(actual.CheckoutName).IsEqualTo("nested/repo");
        workspace.RestoreAssignment(first, "billing", CheckoutPlacement.Managed);
        workspace.RestoreAssignment(second, "Billing", CheckoutPlacement.Managed);
        await Assert.That(workspace.Repositories.Count).IsEqualTo(3);
        await Assert.That(second.Assignment!.CheckoutName).IsEqualTo("Billing");
    }

    [Test]
    public async Task RestoreAssignment_SameRepositoryTwice_IsRefused()
    {
        // Arrange
        WorkspaceAggregate workspace = Restore(Folder);
        GitRepository repository = NewRepository();
        WorkspaceRepository restored = workspace.RestoreAssignment(repository, "billing", CheckoutPlacement.Managed);

        // Act
        Func<WorkspaceRepository> act = () => workspace.RestoreAssignment(repository, "other", CheckoutPlacement.Managed);

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentException>();
        await Assert.That(workspace.Repositories.Single()).IsSameReferenceAs(restored);
        await Assert.That(repository.Assignment).IsSameReferenceAs(restored);
    }

    [Test]
    public async Task RestoreAssignment_NullArgument_IsRefused()
    {
        // Arrange
        WorkspaceAggregate workspace = Restore(Folder);
        GitRepository repository = NewRepository();

        // Act
        Func<WorkspaceRepository> act = () => workspace.RestoreAssignment(null!, "billing", CheckoutPlacement.Managed);

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentNullException>();
        await Assert.That(() => workspace.RestoreAssignment(repository, null!, CheckoutPlacement.Managed)).ThrowsExactly<ArgumentNullException>();
        await Assert.That(() => workspace.RestoreAssignment(repository, "billing", null!)).ThrowsExactly<ArgumentNullException>();
        await Assert.That(workspace.Repositories).IsEmpty();
        await Assert.That(repository.Assignment).IsNull();
    }

    [Test]
    public async Task FindAssignment_UnknownRepository_ReturnsNull()
    {
        // Arrange
        WorkspaceAggregate workspace = Restore(Folder);
        workspace.RestoreAssignment(NewRepository(), "billing", CheckoutPlacement.Managed);

        // Act
        WorkspaceRepository? actual = workspace.FindAssignment(Guid.NewGuid());

        // Assert
        await Assert.That(actual).IsNull();
    }

    [Test]
    public async Task CheckoutPath_ManagedCheckoutWithAFolder_IsBelowTheFolder()
    {
        // Arrange
        WorkspaceAggregate workspace = Restore(Folder);
        GitRepository repository = NewRepository();
        workspace.RestoreAssignment(repository, "billing", CheckoutPlacement.Managed);

        // Act
        string? actual = workspace.CheckoutPath(repository.Id);

        // Assert
        await Assert.That(actual).IsEqualTo(Path.Join(Folder, "repos", "billing"));
    }

    [Test]
    public async Task CheckoutPath_ManagedCheckoutWithoutAUsableFolder_IsNull()
    {
        // Arrange
        WorkspaceAggregate withoutFolder = Restore(null);
        WorkspaceAggregate unusable = Restore("work/lab");
        GitRepository first = NewRepository();
        GitRepository second = NewRepository();
        withoutFolder.RestoreAssignment(first, "billing", CheckoutPlacement.Managed);
        unusable.RestoreAssignment(second, "billing", CheckoutPlacement.Managed);

        // Act
        string? actual = withoutFolder.CheckoutPath(first.Id);

        // Assert
        await Assert.That(actual).IsNull();
        await Assert.That(unusable.CheckoutPath(second.Id)).IsNull();
    }

    [Test]
    public async Task CheckoutPath_ManagedCheckoutWithANameThatIsNotOneDirectory_IsNull()
    {
        // Arrange
        WorkspaceAggregate workspace = Restore(Folder);
        GitRepository repository = NewRepository();
        workspace.RestoreAssignment(repository, "nested/repo", CheckoutPlacement.Managed);

        // Act
        string? actual = workspace.CheckoutPath(repository.Id);

        // Assert
        await Assert.That(actual).IsNull();
    }

    [Test]
    public async Task CheckoutPath_LocalExternalPath_IsReturnedAsGiven()
    {
        // Arrange
        WorkspaceAggregate workspace = Restore(Folder);
        GitRepository repository = NewRepository();
        workspace.RestoreAssignment(repository, "billing", CheckoutPlacement.Restore(ExternalLocal));

        // Act
        string? actual = workspace.CheckoutPath(repository.Id);

        // Assert
        await Assert.That(actual).IsEqualTo(ExternalLocal);
    }

    [Test]
    [Arguments(@"\\server\share\billing")]
    [Arguments("//server/share/billing")]
    [Arguments(@"\\?\C:\billing")]
    public async Task CheckoutPath_ExternalPathThatIsNotLocal_IsNullAndNeverTheFolderPath(string storedPath)
    {
        // Arrange
        WorkspaceAggregate workspace = Restore(Folder);
        GitRepository repository = NewRepository();
        workspace.RestoreAssignment(repository, "billing", CheckoutPlacement.Restore(storedPath));

        // Act
        string? actual = workspace.CheckoutPath(repository.Id);

        // Assert
        await Assert.That(actual).IsNull();
    }

    [Test]
    public async Task CheckoutPath_UnknownRepository_IsNull()
    {
        // Arrange
        WorkspaceAggregate workspace = Restore(Folder);
        workspace.RestoreAssignment(NewRepository(), "billing", CheckoutPlacement.Managed);

        // Act
        string? actual = workspace.CheckoutPath(Guid.NewGuid());

        // Assert
        await Assert.That(actual).IsNull();
    }

    private WorkspaceAggregate Restore(string? folder) => WorkspaceAggregate.Restore(Guid.NewGuid(), _organizationId, "lab", "Lab", folder);

    private GitRepository NewRepository() => new(Guid.NewGuid(), _organizationId);
}
