using Epic.Workspace;
using Epic.Workspace.Domain;
using Xunit;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.UnitTests;

[Trait("Requirement", "workspace-setup")]
public sealed class WorkspaceSetupTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Launch_UsesTheHostsPathComparisonBeforePersisting(bool ignoreCase)
    {
        var store = new RegistrationStore();
        var setup = new WorkspaceRegistration(store, new Folders(ignoreCase));
        WorkspaceRepositoryInput[] inputs = new[] { new WorkspaceRepositoryInput("/repos/API", "API upper", "UPPER"), new WorkspaceRepositoryInput("/repos/api", "API lower", "LOWER") };

        if (ignoreCase)
        {
            WorkspaceSetupException error = Assert.Throws<WorkspaceSetupException>(() => setup.Launch(Guid.NewGuid(), "Workspace", inputs, CancellationToken.None));
            Assert.Contains("only be added once", error.Message);
            Assert.Empty(store.Paths);
        }
        else
        {
            setup.Launch(Guid.NewGuid(), "Workspace", inputs, CancellationToken.None);
            Assert.Equal(new[] { "/repos/API", "/repos/api" }, store.Paths);
        }
    }

    private sealed class Folders(bool ignoreCase) : IRepositoryFolders
    {
        public StringComparer PathComparer => ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        public string NormalizeExistingFolder(string path) => path;
        public RepositoryFolderListing Read(string? path, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class RegistrationStore : IWorkspaceRegistrationStorageService
    {
        private RegisteredWorkspace[] _workspaces = [];
        public string[] Paths { get; private set; } = [];
        public string? CheckoutPath(Guid organizationId, Guid workspaceId, Guid repositoryId) => throw new NotSupportedException();
        public RegisteredWorkspace[] List(Guid organizationId) => _workspaces;
        public bool TryRegister(WorkspaceAggregate workspace, IReadOnlyDictionary<Guid, (string Path, string? ShortName)> checkouts, CancellationToken cancellationToken)
        {
            Paths = checkouts.Values.Select(checkout => checkout.Path).ToArray();
            _workspaces = [new(workspace.Id, workspace.Code, workspace.Name, [])];
            return true;
        }
    }
}
