using Epic.Workspace.Domain;
using Xunit;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.Domain.Tests;

[Trait("Requirement", "workspace-domain")]
public sealed class WorkspaceTests
{
    private readonly Guid _organizationId = Guid.NewGuid();

    [Theory]
    [InlineData("")]
    [InlineData("Upper")]
    [InlineData("café")]
    [InlineData("code١")]
    [InlineData("123456789012345678901")]
    public void WorkspaceCode_RejectsNamesOutsideItsAsciiContract(string code) =>
        Assert.Throws<ArgumentException>(() => NewWorkspace(code));

    [Theory]
    [InlineData(" ")]
    [InlineData("Two\nLines")]
    [InlineData("Two\u2028Lines")]
    public void DisplayName_UsesTheSameRuleForCreationAndRename(string name)
    {
        Assert.ThrowsAny<ArgumentException>(() => NewWorkspace("lab-1", name));
        WorkspaceAggregate workspace = NewWorkspace("lab-1", " Lab ");
        Assert.ThrowsAny<ArgumentException>(() => workspace.Rename(name));

        Assert.Equal("Lab", workspace.Name);
        workspace.Rename(" New name ");
        Assert.Equal("New name", workspace.Name);
        Assert.Equal("lab-1", workspace.Code);
    }

    [Theory]
    [InlineData("CON")]
    [InlineData("nul.txt")]
    [InlineData("COM¹.log")]
    [InlineData("repo.")]
    [InlineData(" repo")]
    [InlineData("repo ")]
    [InlineData("nested/repo")]
    [InlineData("..")]
    public void Creation_RejectsUnsafeCheckoutNames(string name)
    {
        WorkspaceAggregate workspace = NewWorkspace();
        Assert.Throws<ArgumentException>(() => workspace.CreateRepository(name));
        Assert.Empty(workspace.Repositories);
    }

    [Fact]
    public void Assignment_RejectsCaseCollisionsAndForeignRepositories()
    {
        WorkspaceAggregate workspace = NewWorkspace();
        workspace.CreateRepository("Billing");
        var candidate = new GitRepository(Guid.NewGuid(), _organizationId);
        var foreign = new GitRepository(Guid.NewGuid(), Guid.NewGuid());

        Assert.Throws<InvalidOperationException>(() => workspace.AssignRepository(candidate, "billing"));
        Assert.Throws<InvalidOperationException>(() => workspace.AssignRepository(foreign, "other"));

        Assert.Null(candidate.Assignment);
        Assert.Null(foreign.Assignment);
        Assert.Equal("Billing", Assert.Single(workspace.Repositories).CheckoutName);
    }

    [Fact]
    public void Unassignment_AllowsARepositoryToChangeWorkspacesWithoutLosingRemotes()
    {
        WorkspaceAggregate source = NewWorkspace("source");
        WorkspaceAggregate destination = NewWorkspace("destination");
        GitRepository repository = source.CreateRepository("Billing", shortName: "billing");
        Assert.Equal("billing", repository.ShortName);
        Assert.Equal(RepositoryOrigin.Local, repository.Origin);
        Assert.Empty(repository.Remotes);
        Guid id = repository.Id;
        RepositoryRemote remote = repository.LinkRemote(new Uri("file:///repos/billing.git"));

        Assert.Throws<InvalidOperationException>(() => destination.AssignRepository(repository, "Billing"));
        Assert.False(destination.UnassignRepository(repository));
        Assert.True(source.UnassignRepository(repository));
        Assert.Null(repository.Assignment);
        Assert.Empty(source.Repositories);

        destination.AssignRepository(repository, "Billing");

        Assert.Equal(destination.Id, repository.Assignment!.WorkspaceId);
        Assert.Equal(id, Assert.Single(destination.Repositories).RepositoryId);
        Assert.Same(remote, repository.PrimaryRemote);
    }

    private WorkspaceAggregate NewWorkspace(string code = "lab", string name = "Lab") =>
        new(Guid.NewGuid(), _organizationId, code, name);
}
