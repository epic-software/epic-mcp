using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;
using Microsoft.Extensions.Time.Testing;

namespace Epic.UnitTests;

/// <summary>
/// Proves that worktrees are created, removed and opened for review only through an accessible managed
/// checkout, and that the branch selection keeps the tool's rule, against the in-memory checkout store.
/// </summary>
[Property("Boundary", "Unit")]
[Property("Requirement", "workspace-checkout-store")]
public sealed class RepositoryWorktreesTests : IAsyncDisposable
{
    private const string Origin = "https://github.com/energy/pricing.git";
    private const string BranchRule = "Enter an existing branch, or a new branch and a starting revision.";
    private const string ManagedCheckoutRequired = "This operation needs an accessible managed checkout.";
    private static readonly Uri s_address = new(Origin);
    private static readonly string s_folder = OperatingSystem.IsWindows() ? @"C:\work\lab" : "/work/lab";
    private static readonly string s_externalPath = OperatingSystem.IsWindows() ? @"D:\src\tools" : "/src/tools";
    private static readonly string s_outsidePath = OperatingSystem.IsWindows() ? @"D:\elsewhere\pricing-fix" : "/elsewhere/pricing-fix";

    private readonly Guid _organizationId = Guid.NewGuid();
    private readonly Guid _workspaceId = Guid.NewGuid();
    private readonly WorkspaceLayout _layout = WorkspaceLayout.Create(s_folder);
    private readonly InMemoryWorkspaceCheckoutStore _store = new();
    private readonly FakeCheckoutDisk _disk = new();
    private readonly FakeWorktreeReader _reader = new();
    private readonly FakeCheckoutWriter _writer;
    private readonly FakeOriginReader _origins = new();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero));
    private readonly FakeCheckoutScheduler _scheduler = new();
    private readonly CheckoutOperations _operations;
    private readonly RepositoryWorktrees _worktrees;

    /// <summary>
    /// Stores one workspace with a folder and wires the use case to the checkout doubles.
    /// </summary>
    public RepositoryWorktreesTests()
    {
        _store.AddWorkspace(_workspaceId, _organizationId, "lab", "Lab", s_folder);
        _writer = new FakeCheckoutWriter(_disk, _reader);
        _operations = new CheckoutOperations(_store, _disk, _scheduler, _clock);
        _worktrees = new RepositoryWorktrees(_store, _disk, _reader, _writer, _origins, _operations);
    }

    /// <summary>
    /// Stops the checkout operations the tests started.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        await _scheduler.StopAsync();
        _scheduler.Dispose();
    }

    [Test]
    public async Task Parse_ExistingBranchAlone_OpensThatBranch()
    {
        // Act
        var actual = BranchSelection.Parse("feature/login", null, null);

        // Assert
        await Assert.That(actual.Name).IsEqualTo("feature/login");
        await Assert.That(actual.From).IsNull();
    }

    [Test]
    public async Task Parse_NewBranchWithAStart_CreatesThatBranchFromTheStart()
    {
        // Act
        var actual = BranchSelection.Parse(null, "feature/login", "main");

        // Assert
        await Assert.That(actual.Name).IsEqualTo("feature/login");
        await Assert.That(actual.From).IsEqualTo("main");
    }

    [Test]
    [Arguments(null, null, null)]
    [Arguments("feature", "topic", "main")]
    [Arguments("feature", "topic", null)]
    [Arguments("feature", null, "main")]
    [Arguments(null, "topic", null)]
    [Arguments(null, null, "main")]
    [Arguments(" ", null, null)]
    [Arguments(null, " ", "main")]
    [Arguments(null, "topic", " ")]
    [Arguments("bad\nname", null, null)]
    [Arguments(null, "bad\u0007name", "main")]
    [Arguments(null, "topic", "ma\tin")]
    public async Task Parse_NeitherOneFormNorValidText_ThrowsTheBranchRule(string? branch, string? newBranch, string? from)
    {
        // Act
        Action act = () => BranchSelection.Parse(branch, newBranch, from);

        // Assert
        WorkspaceWorktreeException error = (await Assert.That(act).ThrowsExactly<WorkspaceWorktreeException>())!;
        await Assert.That(error.Message).IsEqualTo(BranchRule);
    }

    [Test]
    [Arguments(true, false)]
    [Arguments(false, false)]
    [Arguments(false, true)]
    public async Task Parse_ValueOver256Characters_ThrowsTheBranchRule(bool existing, bool longStart)
    {
        // Arrange
        string tooLong = new('a', 257);
        string? branch = existing ? tooLong : null;
        string? newBranch = existing ? null : longStart ? "topic" : tooLong;
        string? from = existing ? null : longStart ? tooLong : "main";

        // Act
        Action act = () => BranchSelection.Parse(branch, newBranch, from);

        // Assert
        WorkspaceWorktreeException error = (await Assert.That(act).ThrowsExactly<WorkspaceWorktreeException>())!;
        await Assert.That(error.Message).IsEqualTo(BranchRule);
    }

    [Test]
    public async Task Parse_Values256CharactersLong_AcceptsThem()
    {
        // Arrange
        string longest = new('a', 256);

        // Act
        var actual = BranchSelection.Parse(null, longest, longest);

        // Assert
        await Assert.That(actual.Name).IsEqualTo(longest);
        await Assert.That(actual.From).IsEqualTo(longest);
    }

    [Test]
    public async Task CreateAsync_ExistingBranchOnAManagedCheckout_ReturnsTheRowOfTheCreatedWorktree()
    {
        // Arrange
        GitRepository repository = AddManagedCheckout();
        var command = new CreateWorktree(_workspaceId, repository.Id, BranchSelection.Parse("feature/login", null, null));

        // Act
        OverviewWorktree actual = await _worktrees.CreateAsync(command, CancellationToken.None);

        // Assert
        string path = _layout.WorktreePath("pricing", "feature-login");
        await Assert.That(actual.Branch).IsEqualTo("feature/login");
        await Assert.That(actual.Placement).IsEqualTo(WorktreePlacement.Managed);
        await Assert.That(actual.Missing).IsFalse();
        await Assert.That(_writer.Worktrees).IsEquivalentTo(new[]
        {
            new FakeCheckoutWriter.WorktreeCall(_layout.Folder, "pricing", "feature/login", null, null, path),
        });
    }

    [Test]
    public async Task CreateAsync_NewBranch_PassesTheStartToGit()
    {
        // Arrange
        GitRepository repository = AddManagedCheckout();
        var command = new CreateWorktree(_workspaceId, repository.Id, BranchSelection.Parse(null, "topic", "main"));

        // Act
        OverviewWorktree actual = await _worktrees.CreateAsync(command, CancellationToken.None);

        // Assert
        await Assert.That(actual.Branch).IsEqualTo("topic");
        await Assert.That(_writer.Worktrees.Single().NewBranchFrom).IsEqualTo("main");
    }

    [Test]
    public async Task CreateAsync_ExternalCheckout_ThrowsTheManagedCheckoutRule()
    {
        // Arrange
        var repository = new GitRepository(Guid.NewGuid(), _organizationId, RepositoryOrigin.Local);
        repository.LinkRemote(s_address);
        _store.AddRepository(repository, _workspaceId, "tools", s_externalPath);
        _disk.AddCheckout(s_externalPath);
        var command = new CreateWorktree(_workspaceId, repository.Id, BranchSelection.Parse("feature", null, null));

        // Act
        Func<Task> act = () => _worktrees.CreateAsync(command, CancellationToken.None);

        // Assert
        WorkspaceWorktreeException error = (await Assert.That(act).ThrowsExactly<WorkspaceWorktreeException>())!;
        await Assert.That(error.Message).IsEqualTo(ManagedCheckoutRequired);
        await Assert.That(_writer.Worktrees).IsEmpty();
    }

    [Test]
    public async Task CreateAsync_ManagedCheckoutMissingOnDisk_ThrowsTheManagedCheckoutRule()
    {
        // Arrange
        var repository = new GitRepository(Guid.NewGuid(), _organizationId, RepositoryOrigin.Local);
        repository.LinkRemote(s_address);
        _store.AddRepository(repository, _workspaceId, "pricing");
        var command = new CreateWorktree(_workspaceId, repository.Id, BranchSelection.Parse("feature", null, null));

        // Act
        Func<Task> act = () => _worktrees.CreateAsync(command, CancellationToken.None);

        // Assert
        WorkspaceWorktreeException error = (await Assert.That(act).ThrowsExactly<WorkspaceWorktreeException>())!;
        await Assert.That(error.Message).IsEqualTo(ManagedCheckoutRequired);
        await Assert.That(_writer.Worktrees).IsEmpty();
    }

    [Test]
    public async Task Eligibility_RequiresAnAccessibleManagedCheckout()
    {
        GitRepository managed = AddManagedCheckout();
        var external = new GitRepository(Guid.NewGuid(), _organizationId, RepositoryOrigin.Local);
        var missing = new GitRepository(Guid.NewGuid(), _organizationId, RepositoryOrigin.Local);
        _store.AddRepository(external, _workspaceId, "external", s_externalPath);
        _store.AddRepository(missing, _workspaceId, "missing");

        var access = new WorkspaceCheckoutAccess(_store, _disk);
        await Assert.That(access.Resolve(_workspaceId, managed.Id, CancellationToken.None).Eligibility).IsEqualTo(ReviewWorktreeEligibility.Ready);
        await Assert.That(access.Resolve(_workspaceId, external.Id, CancellationToken.None).Eligibility).IsEqualTo(ReviewWorktreeEligibility.RequiresManagedCheckout);
        await Assert.That(access.Resolve(_workspaceId, missing.Id, CancellationToken.None).Eligibility).IsEqualTo(ReviewWorktreeEligibility.MissingCheckout);
    }

    [Test]
    public async Task RemoveAsync_ChangesBeforeDispatch_ReturnsTheUpdatedPreview()
    {
        GitRepository repository = AddManagedCheckout();
        string checkout = _layout.MainCheckoutPath("pricing");
        string path = _layout.WorktreePath("pricing", "feature");
        _reader.AddLocation(checkout, new RepositoryWorktreeLocation("feature-id", path, "feature", false));
        _writer.BeforeRemove = () => _reader.SetLocalOnlyWork(checkout, "A new ignored file");

        WorktreeRemoval update = await _worktrees.RemoveAsync(_workspaceId, repository.Id, "feature-id", null, CancellationToken.None);

        await Assert.That(update.Removed).IsFalse();
        await Assert.That(update.LocalWork).IsEquivalentTo(["A new ignored file"]);
        await Assert.That(update.Confirmation).IsNotNull();
        await Assert.That(_writer.Removals).IsEmpty();
    }

    [Test]
    public async Task RemoveAsync_WorktreeOutsideTheLayout_ThrowsAndRemovesNothing()
    {
        // Arrange
        GitRepository repository = AddManagedCheckout();
        _reader.AddLocation(_layout.MainCheckoutPath("pricing"), new RepositoryWorktreeLocation("outside-id", s_outsidePath, "fix", false));

        // Act
        Func<Task> act = () => _worktrees.RemoveAsync(_workspaceId, repository.Id, "outside-id", null, CancellationToken.None);

        // Assert
        WorkspaceWorktreeException error = (await Assert.That(act).ThrowsExactly<WorkspaceWorktreeException>())!;
        await Assert.That(error.Message).IsEqualTo("Only a managed worktree can be removed here.");
        await Assert.That(_writer.Removals).IsEmpty();
    }

    [Test]
    public async Task ForgetMissingAsync_StaleOutsideWorktree_RequiresConfirmationAndOnlyRemovesTheRegistration()
    {
        GitRepository repository = AddManagedCheckout();
        string checkout = _layout.MainCheckoutPath("pricing");
        _reader.AddLocation(checkout, new RepositoryWorktreeLocation("stale-id", s_outsidePath, null, true) { CanForget = true });

        WorktreeRemoval preview = await _worktrees.ForgetMissingAsync(_workspaceId, repository.Id, "stale-id", null, CancellationToken.None);
        await Assert.That(preview.Removed).IsFalse();
        await Assert.That(preview.Confirmation).IsNotNull();
        await Assert.That((await _reader.LocationsAsync(checkout, CancellationToken.None)).Any(item => item.Id == "stale-id")).IsTrue();

        WorktreeRemoval removed = await _worktrees.ForgetMissingAsync(_workspaceId, repository.Id, "stale-id", preview.Confirmation, CancellationToken.None);
        await Assert.That(removed.Removed).IsTrue();
        await Assert.That((await _reader.LocationsAsync(checkout, CancellationToken.None)).Any(item => item.Id == "stale-id")).IsFalse();
        await Assert.That(_writer.Removals).IsEmpty();
    }

    [Test]
    public async Task ForgetMissingAsync_LiveManagedWorktree_DoesNotFallThroughToDeletion()
    {
        GitRepository repository = AddManagedCheckout();
        string checkout = _layout.MainCheckoutPath("pricing");
        string path = _layout.WorktreePath("pricing", "feature");
        _reader.AddLocation(checkout, new RepositoryWorktreeLocation("live-id", path, "feature", false));

        await Assert.That(() => _worktrees.ForgetMissingAsync(_workspaceId, repository.Id, "live-id", null, CancellationToken.None))
            .ThrowsExactly<WorkspaceWorktreeException>();
        await Assert.That(_writer.Removals).IsEmpty();
    }

    [Test]
    public async Task RemoveAsync_UnknownWorktree_ThrowsAndAsksForARefresh()
    {
        // Arrange
        GitRepository repository = AddManagedCheckout();

        // Act
        Func<Task> act = () => _worktrees.RemoveAsync(_workspaceId, repository.Id, "gone-id", null, CancellationToken.None);

        // Assert
        WorkspaceWorktreeException error = (await Assert.That(act).ThrowsExactly<WorkspaceWorktreeException>())!;
        await Assert.That(error.Message).IsEqualTo("This worktree no longer exists. Refresh the list.");
    }

    [Test]
    public async Task RemoveAsync_ManagedWorktreeWithUncommittedChanges_ReportsTheChanges()
    {
        // Arrange
        GitRepository repository = AddManagedCheckout();
        string path = _layout.WorktreePath("pricing", "feature");
        _reader.AddLocation(_layout.MainCheckoutPath("pricing"), new RepositoryWorktreeLocation("feature-id", path, "feature", false));
        _reader.SetLocalOnlyWork(_layout.MainCheckoutPath("pricing"), "Uncommitted file");

        // Act
        WorktreeRemoval actual = await _worktrees.RemoveAsync(_workspaceId, repository.Id, "feature-id", null, CancellationToken.None);

        // Assert
        await Assert.That(actual.Removed).IsFalse();
        await Assert.That(actual.LocalWork).IsEquivalentTo(["Uncommitted file"]);
        await Assert.That(actual.Confirmation).IsNotNull();
        await Assert.That(_writer.Removals).IsEmpty();
        WorktreeRemoval removed = await _worktrees.RemoveAsync(_workspaceId, repository.Id, "feature-id", actual.Confirmation, CancellationToken.None);
        await Assert.That(removed.Removed).IsTrue();
    }

    [Test]
    public async Task RemoveAsync_ManagedWorktreeWithoutChanges_RemovesIt()
    {
        // Arrange
        GitRepository repository = AddManagedCheckout();
        string path = _layout.WorktreePath("pricing", "feature");
        _reader.AddLocation(_layout.MainCheckoutPath("pricing"), new RepositoryWorktreeLocation("feature-id", path, "feature", false));

        // Act
        WorktreeRemoval actual = await _worktrees.RemoveAsync(_workspaceId, repository.Id, "feature-id", null, CancellationToken.None);

        // Assert
        await Assert.That(actual.Removed).IsTrue();
        await Assert.That(actual.LocalWork).IsEmpty();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task CreateWorktree_PostWriteReadbackFailure_ReturnsCreatedIdentity(bool review)
    {
        GitRepository repository = AddManagedCheckout();
        _origins.Set(_layout.MainCheckoutPath("pricing"), Origin);
        _reader.FailLocationsAfter = 1;

        string created = review
            ? (await _worktrees.OpenReviewAsync(_workspaceId, repository.Id, Head(), CancellationToken.None)).Id
            : (await _worktrees.CreateAsync(new(_workspaceId, repository.Id, BranchSelection.Parse(null, "feature", "main")),
                CancellationToken.None)).Id;

        FakeCheckoutWriter.WorktreeCall write = await Assert.That(_writer.Worktrees).HasSingleItem();
        await Assert.That(created).IsEqualTo(RepositoryWorktreeLocation.IdForPath(write.Path!));
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task CreateWorktree_RegistrationsCannotBeRead_LeavesGitUntouched(bool review)
    {
        GitRepository repository = AddManagedCheckout();
        _origins.Set(_layout.MainCheckoutPath("pricing"), Origin);
        _reader.Failure = new RepositoryChangesException("Worktree operations require Git 2.41.0 or later.");
        var command = new CreateWorktree(_workspaceId, repository.Id, BranchSelection.Parse(null, "feature", "main"));

        Func<Task> create = review
            ? () => _worktrees.OpenReviewAsync(_workspaceId, repository.Id, Head(), CancellationToken.None)
            : () => _worktrees.CreateAsync(command, CancellationToken.None);

        WorkspaceWorktreeException refused = (await Assert.That(create).ThrowsExactly<WorkspaceWorktreeException>())!;
        await Assert.That(refused.InnerException).IsSameReferenceAs(_reader.Failure);
        await Assert.That(_writer.Worktrees).IsEmpty();
    }

    [Test]
    public async Task OpenReviewAsync_OriginChangedAfterVerification_ThrowsAndCreatesNothing()
    {
        // Arrange
        GitRepository repository = AddManagedCheckout();
        _origins.Set(_layout.MainCheckoutPath("pricing"), "https://github.com/energy/other.git");

        // Act
        Func<Task> act = () => _worktrees.OpenReviewAsync(_workspaceId, repository.Id, Head(), CancellationToken.None);

        // Assert
        WorkspaceWorktreeException error = (await Assert.That(act).ThrowsExactly<WorkspaceWorktreeException>())!;
        await Assert.That(error.Message).IsEqualTo("The checkout changed after the pull request was verified. Refresh it and try again.");
        await Assert.That(_writer.Worktrees).IsEmpty();
    }

    [Test]
    public async Task OpenReviewAsync_VerifiedOrigin_ReturnsTheCreatedReviewWorktree()
    {
        // Arrange
        GitRepository repository = AddManagedCheckout();
        _origins.Set(_layout.MainCheckoutPath("pricing"), Origin);

        // Act
        WorkspaceReviewWorktree actual = await _worktrees.OpenReviewAsync(_workspaceId, repository.Id, Head(), CancellationToken.None);

        // Assert
        RepositoryWorktreeLocation[] locations = await _reader.LocationsAsync(_layout.MainCheckoutPath("pricing"), CancellationToken.None);
        await Assert.That(actual.Id).IsEqualTo(locations.Single(location => location.Path == _layout.WorktreePath("pricing", "pr-42")).Id);
    }

    [Test]
    public async Task OpenReviewAsync_UnknownWorkspace_ThrowsAWorktreeException()
    {
        // Arrange
        var unknown = Guid.NewGuid();

        // Act
        Func<Task> act = () => _worktrees.OpenReviewAsync(unknown, Guid.NewGuid(), Head(), CancellationToken.None);

        // Assert
        WorkspaceWorktreeException error = (await Assert.That(act).ThrowsExactly<WorkspaceWorktreeException>())!;
        await Assert.That(error.Message).IsEqualTo("This workspace is not available on this Epic host.");
    }

    private GitRepository AddManagedCheckout()
    {
        var repository = new GitRepository(Guid.NewGuid(), _organizationId, RepositoryOrigin.Local);
        repository.LinkRemote(s_address);
        _store.AddRepository(repository, _workspaceId, "pricing");
        string path = _disk.AddManagedCheckout(_layout, "pricing");
        _reader.SetLocations(path, new RepositoryWorktreeLocation("main-id", path, "main", false));
        return repository;
    }

    private static WorkspaceReviewHead Head()
    {
        _ = GitObjectId.TryParse(new string('a', 40), out GitObjectId? commit);
        return new WorkspaceReviewHead(42, Origin, s_address, "refs/pull/42/head", commit!);
    }
}
