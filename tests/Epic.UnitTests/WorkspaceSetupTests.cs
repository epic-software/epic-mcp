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
        WorkspaceRegistration registration = Sut;
        Guid draft = registration.Entry(create: true, cancellationToken).DraftId!.Value;
        registration.Launch(draft, "Workspace", inputs, cancellationToken);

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

    /// <summary>
    /// A name the Workspace model refuses becomes a setup failure that states the rule and nothing else.
    /// </summary>
    [Test]
    [Arguments(" ", "Repository", "Supply a nonblank workspace name.")]
    [Arguments("Two\nLines", "Repository", "Use 1 through 200 characters on one line.")]
    [Arguments("Workspace", "nested/repo", "Use a portable checkout directory name of 1 through 100 characters.")]
    public async Task Launch_NameBreaksAWorkspaceRule_ReportsTheRule(string workspace, string repository, string expected,
        CancellationToken cancellationToken)
    {
        // Arrange
        WorkspaceRepositoryInput[] inputs = [new("/repos/api", repository, "API")];

        // Act
        Action launch = () => Sut.Launch(Guid.NewGuid(), workspace, inputs, cancellationToken);

        // Assert
        WorkspaceSetupException error = (await Assert.That(launch).ThrowsExactly<WorkspaceSetupException>())!;
        await Assert.That(error.Message).IsEqualTo(expected);
        await Assert.That(_store.Paths).IsEmpty();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Entry_CancellationDuringCatalogRead_PreventsReturningAnEntry(bool create)
    {
        // Arrange
        using var request = new CancellationTokenSource();
        var reads = 0;
        CancellationToken observed = CancellationToken.None;
        _store.OnList = token =>
        {
            reads++;
            observed = token;
            request.Cancel();
        };

        // Act
        Func<WorkspaceEntry> entry = () => Sut.Entry(create, request.Token);

        // Assert
        await Assert.That(entry).Throws<OperationCanceledException>();
        await Assert.That(observed).IsEqualTo(request.Token);
        await Assert.That(entry).Throws<OperationCanceledException>();
        await Assert.That(reads).IsEqualTo(1);
    }

    private sealed class Folders : IRepositoryFolders
    {
        public StringComparer PathComparer { get; set; } = StringComparer.Ordinal;
        public string NormalizeFolderPath(string path) => path;
        public string NormalizeExistingFolder(string path) => path;
        public RepositoryFolderListing Read(string? path, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class RegistrationStore : IWorkspaceRegistrationStorageService
    {
        private RegisteredWorkspace[] _workspaces = [];
        public string[] Paths { get; private set; } = [];
        public bool CanCreateWorkspace => true;
        public Guid CreateSetupDraft(TimeSpan lifetime, CancellationToken cancellationToken) => Guid.NewGuid();
        public WorkspaceSetupRegistrationOutcome RegisterSetup(WorkspaceAggregate workspace,
            IReadOnlyDictionary<Guid, (string Path, string? ShortName)> checkouts, bool foldersAvailable, CancellationToken cancellationToken) =>
            TryRegister(workspace, checkouts, cancellationToken)
                ? WorkspaceSetupRegistrationOutcome.Saved : WorkspaceSetupRegistrationOutcome.DifferentRegistration;
        public Action<CancellationToken>? OnList { get; set; }
        public RegisteredWorkspace[] List(Guid organizationId, CancellationToken cancellationToken = default)
        {
            OnList?.Invoke(cancellationToken);
            return _workspaces;
        }
        public bool TryRegister(WorkspaceAggregate workspace, IReadOnlyDictionary<Guid, (string Path, string? ShortName)> checkouts, CancellationToken cancellationToken)
        {
            Paths = checkouts.Values.Select(checkout => checkout.Path).ToArray();
            _workspaces = [new(workspace.Id, workspace.Code, workspace.Name, [])];
            return true;
        }
    }
}
