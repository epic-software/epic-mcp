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
        await Assert.That(act).ThrowsExactly<ArgumentException>();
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
        await Assert.That(act).Throws<ArgumentException>();
        WorkspaceAggregate workspace = NewWorkspace("lab-1", " Lab ");
        await Assert.That(() => workspace.Rename(name)).Throws<ArgumentException>();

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
        await Assert.That(act).ThrowsExactly<ArgumentException>();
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
    public async Task Unassignment_AllowsARepositoryToChangeWorkspacesWithoutLosingRemotes()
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

        destination.AssignRepository(repository, "Billing");

        await Assert.That(repository.Assignment!.WorkspaceId).IsEqualTo(destination.Id);
        await Assert.That((destination.Repositories.Single()).RepositoryId).IsEqualTo(id);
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
        await Assert.That(act).ThrowsExactly<ArgumentException>();
        await Assert.That(() => workspace.ChooseFolder(Root)).ThrowsExactly<ArgumentException>();
        await Assert.That(workspace.Folder).IsEqualTo(folder);

        workspace.ClearFolder();

        await Assert.That(workspace.Folder).IsNull();
        await Assert.That(workspace.Layout).IsNull();
    }

    // The folder rule reads only the text, so the drive does not have to exist.
    private static string Root => OperatingSystem.IsWindows() ? @"C:\" : "/";

    private WorkspaceAggregate NewWorkspace(string code = "lab", string name = "Lab") =>
        new(Guid.NewGuid(), _organizationId, code, name);
}
