using Epic.Workspace.Domain;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.Domain.Tests;

[Property("Requirement", "workspace-domain")]
public sealed class WorkspaceTests
{
    private WorkspaceAggregate Sut => NewWorkspace();

    private readonly Guid _organizationId = Guid.NewGuid();

    [Test]
    [Arguments("")]
    [Arguments("Upper")]
    [Arguments("café")]
    [Arguments("code١")]
    [Arguments("123456789012345678901")]
    public async Task WorkspaceCode_RejectsNamesOutsideItsAsciiContract(string code)
    {
        // Arrange

        // Act
        Func<WorkspaceAggregate> act = () => NewWorkspace(code);

        // Assert
        WorkspaceRuleException error = (await Assert.That(act).ThrowsExactly<WorkspaceRuleException>())!;
        await Assert.That(error.Member).IsEqualTo("code");
    }

    [Test]
    [Arguments(" ")]
    [Arguments("Two\nLines")]
    [Arguments("Two\u2028Lines")]
    public async Task DisplayName_UsesTheSameRuleForCreationAndRename(string name)
    {
        // Arrange

        // Act
        Func<WorkspaceAggregate> act = () => NewWorkspace("lab-1", name);

        // Assert
        WorkspaceRuleException error = (await Assert.That(act).ThrowsExactly<WorkspaceRuleException>())!;
        await Assert.That(error.Member).IsEqualTo("name");
        WorkspaceAggregate workspace = NewWorkspace("lab-1", " Lab ");
        await Assert.That(() => workspace.Rename(name)).ThrowsExactly<WorkspaceRuleException>();

        await Assert.That(workspace.Name).IsEqualTo("Lab");
        workspace.Rename(" New name ");
        await Assert.That(workspace.Name).IsEqualTo("New name");
        await Assert.That(workspace.Code).IsEqualTo("lab-1");
    }

    [Test]
    [Arguments("CON")]
    [Arguments("nul.txt")]
    [Arguments("COM¹.log")]
    [Arguments("repo.")]
    [Arguments(" repo")]
    [Arguments("repo ")]
    [Arguments("nested/repo")]
    [Arguments("..")]
    public async Task Creation_RejectsUnsafeCheckoutNames(string name)
    {
        // Arrange
        WorkspaceAggregate workspace = Sut;

        // Act
        Func<GitRepository> act = () => workspace.CreateRepository(name);

        // Assert
        await Assert.That(act).ThrowsExactly<WorkspaceRuleException>();
        await Assert.That(workspace.Repositories).IsEmpty();
    }

    [Test]
    public async Task Assignment_RejectsCaseCollisionsAndForeignRepositories()
    {
        // Arrange
        WorkspaceAggregate workspace = Sut;
        workspace.CreateRepository("Billing");
        var candidate = new GitRepository(Guid.NewGuid(), _organizationId);
        var foreign = new GitRepository(Guid.NewGuid(), Guid.NewGuid());

        // Act
        Action act = () => workspace.AssignRepository(candidate, "billing");

        // Assert
        await Assert.That(act).ThrowsExactly<InvalidOperationException>();
        await Assert.That(() => workspace.AssignRepository(foreign, "other")).ThrowsExactly<InvalidOperationException>();

        await Assert.That(candidate.Assignment).IsNull();
        await Assert.That(foreign.Assignment).IsNull();
        await Assert.That((workspace.Repositories.Single()).CheckoutName).IsEqualTo("Billing");
    }

    [Test]
    public async Task Unassignment_PreservesTheOwnerAndAllowsItToRestoreTheCheckout()
    {
        // Arrange
        WorkspaceAggregate source = NewWorkspace("source");
        WorkspaceAggregate destination = NewWorkspace("destination");

        // Act
        GitRepository repository = source.CreateRepository("Billing", shortName: "billing");

        // Assert
        await Assert.That(repository.ShortName).IsEqualTo("billing");
        await Assert.That(repository.Origin).IsEqualTo(RepositoryOrigin.Local);
        await Assert.That(repository.Remotes).IsEmpty();
        Guid id = repository.Id;
        RepositoryRemote remote = repository.LinkRemote(new Uri("file:///repos/billing.git"));

        await Assert.That(() => destination.AssignRepository(repository, "Billing")).ThrowsExactly<InvalidOperationException>();
        await Assert.That(destination.UnassignRepository(repository)).IsFalse();
        await Assert.That(source.UnassignRepository(repository)).IsTrue();
        await Assert.That(repository.Assignment).IsNull();
        await Assert.That(source.Repositories).IsEmpty();

        await Assert.That(repository.OwnerWorkspaceId).IsEqualTo(source.Id);
        await Assert.That(() => destination.AssignRepository(repository, "Billing")).ThrowsExactly<InvalidOperationException>();
        await Assert.That(destination.Repositories).IsEmpty();
        source.AssignRepository(repository, "Billing");
        await Assert.That(repository.Assignment!.WorkspaceId).IsEqualTo(source.Id);
        await Assert.That(source.Repositories.Single().RepositoryId).IsEqualTo(id);
        await Assert.That(repository.PrimaryRemote).IsSameReferenceAs(remote);
    }

    [Test]
    public async Task Folder_ChosenFolder_IsNormalizedAndComposesTheManagedPaths()
    {
        // Arrange
        WorkspaceAggregate workspace = Sut;
        string folder = Path.Combine(Root, "work", "lab");

        // Act
        workspace.ChooseFolder(folder + Path.DirectorySeparatorChar);

        // Assert
        await Assert.That(workspace.Folder).IsEqualTo(folder);
        await Assert.That(workspace.Layout!.MainCheckoutPath("Billing")).IsEqualTo(Path.Combine(folder, "repos", "Billing"));
    }

    [Test]
    public async Task Folder_RejectedFolder_KeepsTheChosenOneUntilItIsCleared()
    {
        // Arrange
        WorkspaceAggregate workspace = Sut;
        string folder = Path.Combine(Root, "work", "lab");
        await Assert.That(workspace.Folder).IsNull();
        workspace.ChooseFolder(folder);

        // Act
        Action act = () => workspace.ChooseFolder(@"\\server\share\lab");

        // Assert
        await Assert.That(act).ThrowsExactly<WorkspaceRuleException>();
        await Assert.That(() => workspace.ChooseFolder(Root)).ThrowsExactly<WorkspaceRuleException>();
        await Assert.That(workspace.Folder).IsEqualTo(folder);

        workspace.ClearFolder();

        await Assert.That(workspace.Folder).IsNull();
        await Assert.That(workspace.Layout).IsNull();
    }

    [Test]
    public async Task Assignment_WithoutAPlacement_ResolvesBelowTheFolderOnceOneIsChosen()
    {
        // Arrange
        WorkspaceAggregate workspace = Sut;
        string folder = Path.Combine(Root, "work", "lab");

        // Act
        GitRepository repository = workspace.CreateRepository("Billing");

        // Assert
        await Assert.That(repository.Assignment!.Placement).IsEqualTo(CheckoutPlacement.Managed);
        await Assert.That(workspace.CheckoutPath(repository.Id)).IsNull();

        workspace.ChooseFolder(folder);

        await Assert.That(workspace.CheckoutPath(repository.Id)).IsEqualTo(Path.Combine(folder, "repos", "Billing"));
        await Assert.That(workspace.CheckoutPath(Guid.NewGuid())).IsNull();
    }

    [Test]
    public async Task Assignment_ExternalPlacement_KeepsItsOwnPathWhateverTheFolderIs()
    {
        // Arrange
        WorkspaceAggregate workspace = Sut;
        string external = Path.Combine(Root, "elsewhere", "billing");
        workspace.ChooseFolder(Path.Combine(Root, "work", "lab"));

        // Act
        GitRepository repository = workspace.CreateRepository("Billing", placement: CheckoutPlacement.External(external));

        // Assert
        await Assert.That(repository.Assignment!.Placement.IsManaged).IsFalse();
        await Assert.That(workspace.CheckoutPath(repository.Id)).IsEqualTo(external);

        workspace.ChooseFolder(Path.Combine(Root, "work", "moved"));

        await Assert.That(workspace.CheckoutPath(repository.Id)).IsEqualTo(external);
    }

    [Test]
    public async Task Link_ChosenFolder_PlacesTheCloneBelowRepos()
    {
        // Arrange
        WorkspaceAggregate workspace = Sut;
        string folder = Path.Combine(Root, "work", "lab");
        workspace.ChooseFolder(folder);
        var repository = new GitRepository(Guid.NewGuid(), _organizationId);

        // Act
        WorkspaceRepository assignment = workspace.Link(repository, "Billing");

        // Assert
        await Assert.That(assignment.Placement).IsEqualTo(CheckoutPlacement.Managed);
        await Assert.That(repository.Assignment).IsSameReferenceAs(assignment);
        await Assert.That(workspace.CheckoutPath(repository.Id)).IsEqualTo(Path.Combine(folder, "repos", "Billing"));
    }

    [Test]
    public async Task Link_WithoutAFolder_IsRefused()
    {
        // Arrange
        WorkspaceAggregate workspace = Sut;
        var repository = new GitRepository(Guid.NewGuid(), _organizationId);

        // Act
        Action act = () => workspace.Link(repository, "Billing");

        // Assert
        await Assert.That(act).ThrowsExactly<InvalidOperationException>();
        await Assert.That(repository.Assignment).IsNull();
        await Assert.That(workspace.Repositories).IsEmpty();
    }

    [Test]
    [Arguments(".git")]
    [Arguments(".epic-clone-1")]
    [Arguments("nested/repo")]
    [Arguments("repo.")]
    public async Task Link_NameStartingWithAPeriodOrUnsafeName_IsRefused(string name)
    {
        // Arrange
        WorkspaceAggregate workspace = Sut;
        workspace.ChooseFolder(Path.Combine(Root, "work", "lab"));
        var repository = new GitRepository(Guid.NewGuid(), _organizationId);

        // Act
        Action act = () => workspace.Link(repository, name);

        // Assert
        await Assert.That(act).ThrowsExactly<WorkspaceRuleException>();
        await Assert.That(repository.Assignment).IsNull();
        await Assert.That(workspace.Repositories).IsEmpty();
    }

    [Test]
    public async Task Link_NameOrRepositoryAlreadyHeld_IsRefused()
    {
        // Arrange
        WorkspaceAggregate workspace = Sut;
        workspace.ChooseFolder(Path.Combine(Root, "work", "lab"));
        var linked = new GitRepository(Guid.NewGuid(), _organizationId);
        workspace.Link(linked, "Billing");
        var other = new GitRepository(Guid.NewGuid(), _organizationId);

        // Act
        Action act = () => workspace.Link(other, "billing");

        // Assert
        await Assert.That(act).ThrowsExactly<InvalidOperationException>();
        await Assert.That(() => workspace.Link(linked, "Billing-2")).ThrowsExactly<InvalidOperationException>();
        await Assert.That(other.Assignment).IsNull();
        await Assert.That(workspace.Repositories.Single().CheckoutName).IsEqualTo("Billing");
    }

    [Test]
    public async Task Adopt_ExternalCheckout_ResolvesBelowTheFolderUnderTheSameIdentity()
    {
        // Arrange
        WorkspaceAggregate workspace = Sut;
        string folder = Path.Combine(Root, "work", "lab");
        workspace.ChooseFolder(folder);
        GitRepository repository = workspace.CreateRepository("Billing",
            placement: CheckoutPlacement.External(Path.Combine(Root, "elsewhere", "billing")));
        WorkspaceRepository before = repository.Assignment!;

        // Act
        WorkspaceRepository adopted = workspace.Adopt(repository.Id);

        // Assert
        await Assert.That(adopted).IsSameReferenceAs(before);
        await Assert.That(adopted.Placement).IsEqualTo(CheckoutPlacement.Managed);
        await Assert.That(workspace.CheckoutPath(repository.Id)).IsEqualTo(Path.Combine(folder, "repos", "Billing"));
        await Assert.That(workspace.UnassignRepository(repository)).IsTrue();
    }

    [Test]
    public async Task Adopt_ManagedCheckoutUnknownRepositoryOrNoFolder_IsRefused()
    {
        // Arrange
        WorkspaceAggregate withoutFolder = Sut;
        string external = Path.Combine(Root, "elsewhere", "billing");
        GitRepository waiting = withoutFolder.CreateRepository("Billing", placement: CheckoutPlacement.External(external));
        WorkspaceAggregate workspace = Sut;
        workspace.ChooseFolder(Path.Combine(Root, "work", "lab"));
        GitRepository managed = workspace.CreateRepository("Managed");

        // Act
        Action act = () => workspace.Adopt(managed.Id);

        // Assert
        await Assert.That(act).ThrowsExactly<InvalidOperationException>();
        await Assert.That(() => workspace.Adopt(Guid.NewGuid())).ThrowsExactly<InvalidOperationException>();
        await Assert.That(() => withoutFolder.Adopt(waiting.Id)).ThrowsExactly<InvalidOperationException>();
        await Assert.That(withoutFolder.CheckoutPath(waiting.Id)).IsEqualTo(external);
    }

    [Test]
    public async Task ClearFolder_ManagedCheckout_KeepsTheFolderUntilTheCheckoutIsReleased()
    {
        // Arrange
        WorkspaceAggregate workspace = Sut;
        string folder = Path.Combine(Root, "work", "lab");
        workspace.ChooseFolder(folder);
        workspace.CreateRepository("External", placement: CheckoutPlacement.External(Path.Combine(Root, "elsewhere", "external")));
        var linked = new GitRepository(Guid.NewGuid(), _organizationId);
        workspace.Link(linked, "Billing");

        // Act
        Action act = () => workspace.ClearFolder();

        // Assert
        await Assert.That(act).ThrowsExactly<InvalidOperationException>();
        await Assert.That(workspace.Folder).IsEqualTo(folder);

        await Assert.That(workspace.UnassignRepository(linked)).IsTrue();
        workspace.ClearFolder();

        await Assert.That(workspace.Folder).IsNull();
        await Assert.That(workspace.Repositories.Single().CheckoutName).IsEqualTo("External");
    }

    // The folder rule reads only the text, so the drive does not have to exist.
    private static string Root => OperatingSystem.IsWindows() ? @"C:\" : "/";

    private WorkspaceAggregate NewWorkspace(string code = "lab", string name = "Lab") =>
        new(Guid.NewGuid(), _organizationId, code, name);
}
