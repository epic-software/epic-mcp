using Epic.Workspace;
using Epic.Workspace.Domain;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.UnitTests;

[Property("Requirement", "workspace-setup")]
public sealed class WorkspaceSetupTests
{
    private readonly RegistrationStore _store = new();
    private readonly Folders _folders = new();
    private WorkspaceRegistration Sut => new(_store, _folders);

    [Test]
    public async Task Launch_CaseSensitivePaths_RegistersBothCheckouts(CancellationToken cancellationToken)
    {
        // Arrange
        _folders.PathComparer = StringComparer.Ordinal;
        WorkspaceRepositoryInput[] inputs = [new("/repos/API", "Upper", "UPPER"), new("/repos/api", "Lower", "LOWER")];

        // Act
        Sut.Launch(Guid.NewGuid(), "Workspace", inputs, cancellationToken);

        // Assert
        await Assert.That(_store.Paths).IsEquivalentTo(["/repos/API", "/repos/api"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task Launch_CaseInsensitiveDuplicate_RejectsBothCheckouts(CancellationToken cancellationToken)
    {
        // Arrange
        _folders.PathComparer = StringComparer.OrdinalIgnoreCase;
        WorkspaceRepositoryInput[] inputs = [new("/repos/API", "Upper", "UPPER"), new("/repos/api", "Lower", "LOWER")];

        // Act
        Action launch = () => Sut.Launch(Guid.NewGuid(), "Workspace", inputs, cancellationToken);

        // Assert
        await Assert.That(launch).Throws<WorkspaceSetupException>();
        await Assert.That(_store.Paths).IsEmpty();
    }

    private sealed class Folders : IRepositoryFolders
    {
        public StringComparer PathComparer { get; set; } = StringComparer.Ordinal;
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
