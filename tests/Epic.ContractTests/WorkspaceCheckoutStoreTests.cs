using Epic.Database.Migrations;
using Epic.Index;
using Epic.Index.Data.Sql;
using Epic.Infra.Git;
using Epic.Modules.Workspace;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Epic.Workspace.Domain;
using Microsoft.Extensions.DependencyInjection;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.ContractTests;

/// <summary>
/// Verifies the checkout store on a migrated SQLite database: what one operation rebuilds, and what a use case stores through it.
/// </summary>
[Property("Requirement", "module-persistence-boundaries")]
public sealed class WorkspaceCheckoutStoreTests : IDisposable
{
    private const string Locator = "energy/pricing";
    private const string CloneAddress = "https://github.com/" + Locator + ".git";
    private const string Organization = "https://github.com/energy";
    private const string NativeId = "42";
    private static readonly Guid s_hostId = Guid.NewGuid();
    private static readonly Guid s_otherHostId = Guid.NewGuid();
    private static readonly DateTimeOffset s_started = new DateTimeOffset(2026, 12, 8, 10, 0, 0, TimeSpan.FromHours(2)).AddTicks(1234567);
    private readonly TemporaryDirectory _directory = new();

    /// <summary>
    /// Removes the database after the participating adapters have released their handles.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// A workspace is rebuilt with its folder, its checkouts in name order, their placement and every retained remote.
    /// </summary>
    [Test]
    public async Task Find_ManagedAndExternalCheckouts_RebuildsFolderPlacementAndRemotesInOrder()
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, WorkspaceLayout layout) = Register(host, "one", cancellation, external: true);
        Guid connection = Connect(host, workspace, cancellation);
        IWorkspaceCheckoutStore store = host.GetRequiredService<IWorkspaceCheckoutStore>();
        Guid external = store.Read(reader => reader.Find(workspace)!.Repositories.Single().Id, cancellation);
        Guid managed = Link(store, workspace, HostedCandidate(connection, NativeId, "energy/billing"), "billing", cancellation);
        string organization = WorkspaceCatalogScope.OrganizationId.ToString("D");
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            db.InsertRemote(external.ToString("D"), 0, organization, "https://example.test/pricing.git", null, null, null);
            db.InsertRemote(external.ToString("D"), 1, organization, CloneAddress, connection.ToString("D"), Locator, null);
        }

        await using ServiceProvider reopened = Compose(path, WorkspaceAccess.Unrestricted);

        // Act
        WorkspaceCheckouts? found = reopened.GetRequiredService<IWorkspaceCheckoutStore>().Read(reader => reader.Find(workspace), cancellation);

        // Assert
        await Assert.That(found).IsNotNull();
        WorkspaceAggregate rebuilt = found!.Workspace;
        await Assert.That(rebuilt.Id).IsEqualTo(workspace);
        await Assert.That(rebuilt.Code).IsEqualTo("one");
        await Assert.That(rebuilt.Folder).IsEqualTo(layout.Folder);
        await Assert.That(found.Repositories.Select(repository => repository.Id)).IsEquivalentTo(new[] { managed, external }, CollectionOrdering.Matching);

        GitRepository billing = found.Repositories[0];
        await Assert.That(billing.Origin).IsEqualTo(RepositoryOrigin.GitHub);
        await Assert.That(billing.ShortName).IsEqualTo("energy/billing");
        await Assert.That(billing.Assignment!.CheckoutName).IsEqualTo("billing");
        await Assert.That(billing.Assignment.Placement.IsManaged).IsTrue();
        await Assert.That(rebuilt.CheckoutPath(managed)).IsEqualTo(layout.MainCheckoutPath("billing"));
        RepositoryRemote hosted = await Assert.That(billing.Remotes).HasSingleItem();
        await Assert.That(hosted.CloneUrl).IsEqualTo(new Uri("https://github.com/energy/billing.git"));
        await Assert.That(hosted.HostedTarget!.ConnectionId).IsEqualTo(connection);
        await Assert.That(hosted.HostedTarget.RepositoryLocator).IsEqualTo("energy/billing");
        await Assert.That(hosted.HostedTarget.Identity).IsEqualTo(new RepositoryIdentity("github", Organization, NativeId));

        GitRepository pricing = found.Repositories[1];
        await Assert.That(pricing.Origin).IsEqualTo(RepositoryOrigin.Local);
        await Assert.That(pricing.ShortName).IsEqualTo("Pricing service");
        await Assert.That(pricing.Assignment!.CheckoutName).IsEqualTo("pricing");
        await Assert.That(pricing.Assignment.Placement.ExternalPath).IsEqualTo(ExternalPath("one"));
        await Assert.That(rebuilt.CheckoutPath(external)).IsEqualTo(ExternalPath("one"));
        await Assert.That(rebuilt.FindAssignment(external)).IsSameReferenceAs(pricing.Assignment);
        await Assert.That(found.Find(external)).IsSameReferenceAs(pricing);
        await Assert.That(pricing.Remotes.Count).IsEqualTo(2);
        await Assert.That(pricing.Remotes[0].CloneUrl).IsEqualTo(new Uri("https://example.test/pricing.git"));
        await Assert.That(pricing.Remotes[0].HostedTarget).IsNull();
        await Assert.That(pricing.Remotes[1].CloneUrl).IsEqualTo(new Uri(CloneAddress));
        await Assert.That(pricing.Remotes[1].HostedTarget!.ConnectionId).IsEqualTo(connection);
        await Assert.That(pricing.Remotes[1].HostedTarget!.RepositoryLocator).IsEqualTo(Locator);
        await Assert.That(pricing.Remotes[1].HostedTarget!.Identity).IsNull();
    }

    /// <summary>
    /// A host limited to one workspace finds only that one, in a read and in a write, and an unknown identity finds nothing.
    /// </summary>
    [Test]
    public async Task Find_UnknownWorkspaceOrOutsideTheLimit_ReturnsNull()
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid permitted, _) = Register(host, "one", cancellation);
        (Guid hidden, _) = Register(host, "two", cancellation);
        await using ServiceProvider limited = Compose(path, WorkspaceAccess.Only(permitted));
        IWorkspaceCheckoutStore store = limited.GetRequiredService<IWorkspaceCheckoutStore>();

        // Act
        WorkspaceCheckouts? own = store.Read(reader => reader.Find(permitted), cancellation);
        WorkspaceCheckouts? outside = store.Read(reader => reader.Find(hidden), cancellation);
        WorkspaceCheckouts? outsideInWrite = store.Write(writer => writer.Find(hidden), cancellation);
        WorkspaceCheckouts? unknown = store.Read(reader => reader.Find(Guid.NewGuid()), cancellation);

        // Assert
        await Assert.That(own).IsNotNull();
        await Assert.That(own!.Workspace.Id).IsEqualTo(permitted);
        await Assert.That(own.Repositories).IsEmpty();
        await Assert.That(outside).IsNull();
        await Assert.That(outsideInWrite).IsNull();
        await Assert.That(unknown).IsNull();
    }

    /// <summary>
    /// A hosted candidate gets every repository on its connection, each rebuilt once and each telling which workspace holds it.
    /// </summary>
    [Test]
    public async Task SharingRemote_HostedCandidate_ReturnsTheRepositoriesOfItsConnectionWithTheirHolders()
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, _) = Register(host, "one", cancellation);
        (Guid hidden, _) = Register(host, "two", cancellation);
        Guid connection = Connect(host, workspace, cancellation);
        IWorkspaceCheckoutStore unrestricted = host.GetRequiredService<IWorkspaceCheckoutStore>();
        Guid own = Link(unrestricted, workspace, HostedCandidate(connection, NativeId), "pricing", cancellation);
        Guid foreign = Link(unrestricted, hidden, HostedCandidate(connection, "43", "energy/billing"), "billing", cancellation);
        Guid released = Link(unrestricted, workspace, HostedCandidate(connection, "44", "energy/ledger"), "ledger", cancellation);
        Release(unrestricted, workspace, released, cancellation);
        Link(unrestricted, workspace, Candidate("https://example.test/other.git"), "other", cancellation);
        await using ServiceProvider limited = Compose(path, WorkspaceAccess.Only(workspace));

        // Act
        (WorkspaceCheckouts loaded, GitRepository[] sharing) = limited.GetRequiredService<IWorkspaceCheckoutStore>().Read(reader =>
        {
            WorkspaceCheckouts checkouts = reader.Find(workspace)!;
            return (checkouts, reader.SharingRemote(HostedCandidate(connection, "99", "energy/new")));
        }, cancellation);

        // Assert
        await Assert.That(sharing.Select(repository => repository.Id).Order())
            .IsEquivalentTo(new[] { own, foreign, released }.Order(), CollectionOrdering.Matching);
        GitRepository held = sharing.Single(repository => repository.Id == own);
        await Assert.That(held).IsSameReferenceAs(loaded.Find(own));
        await Assert.That(held.Assignment).IsSameReferenceAs(loaded.Workspace.FindAssignment(own));
        WorkspaceRepository elsewhere = sharing.Single(repository => repository.Id == foreign).Assignment!;
        await Assert.That(elsewhere.WorkspaceId).IsEqualTo(hidden);
        await Assert.That(elsewhere.CheckoutName).IsEqualTo("billing");
        await Assert.That(elsewhere.Placement.IsManaged).IsTrue();
        GitRepository free = sharing.Single(repository => repository.Id == released);
        await Assert.That(free.Assignment).IsNull();
        await Assert.That((await Assert.That(free.Remotes).HasSingleItem()).HostedTarget!.Identity)
            .IsEqualTo(new RepositoryIdentity("github", Organization, "44"));
    }

    /// <summary>
    /// A repository also matches by its address alone, which is all a clone has when no provider verified its origin.
    /// </summary>
    [Test]
    public async Task SharingRemote_CandidateAddressIsRetained_MatchesByAddressWithoutAConnection()
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, _) = Register(host, "one", cancellation);
        Guid connection = Connect(host, workspace, cancellation);
        IWorkspaceCheckoutStore store = host.GetRequiredService<IWorkspaceCheckoutStore>();
        Guid tracked = Link(store, workspace, Candidate(CloneAddress), "pricing", cancellation);
        Guid sibling = Link(store, workspace, HostedCandidate(connection, "43", "energy/billing"), "billing", cancellation);

        // Act
        GitRepository[] forHosted = store.Read(reader => reader.SharingRemote(HostedCandidate(connection, NativeId)), cancellation);
        GitRepository[] forClone = store.Read(reader => reader.SharingRemote(Candidate(CloneAddress)), cancellation);
        GitRepository[] forUnknownAddress = store.Read(reader => reader.SharingRemote(Candidate("https://example.test/unknown.git")), cancellation);
        GitRepository[] withoutRemote = store.Read(reader => reader.SharingRemote(Candidate(null)), cancellation);

        // Assert
        await Assert.That(forHosted.Select(repository => repository.Id).Order())
            .IsEquivalentTo(new[] { tracked, sibling }.Order(), CollectionOrdering.Matching);
        GitRepository byAddress = await Assert.That(forClone).HasSingleItem();
        await Assert.That(byAddress.Id).IsEqualTo(tracked);
        await Assert.That(byAddress.Assignment!.WorkspaceId).IsEqualTo(workspace);
        await Assert.That(byAddress.Assignment.CheckoutName).IsEqualTo("pricing");
        await Assert.That(forUnknownAddress).IsEmpty();
        await Assert.That(withoutRemote).IsEmpty();
    }

    /// <summary>
    /// Linking a repository that storage does not know stores the repository, its remotes and its assignment together.
    /// </summary>
    [Test]
    public async Task AddAssignment_NewRepository_StoresTheRepositoryItsRemotesAndTheAssignment()
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, WorkspaceLayout layout) = Register(host, "one", cancellation);
        Guid connection = Connect(host, workspace, cancellation);
        GitRepository candidate = HostedCandidate(connection, NativeId);

        // Act
        host.GetRequiredService<IWorkspaceCheckoutStore>().Write(writer =>
        {
            WorkspaceCheckouts loaded = writer.Find(workspace)!;
            loaded.Workspace.Link(candidate, "pricing");
            writer.AddAssignment(candidate);
            return true;
        }, cancellation);

        // Assert
        await using ServiceProvider reopened = Compose(path, WorkspaceAccess.Unrestricted);
        WorkspaceCheckouts stored = reopened.GetRequiredService<IWorkspaceCheckoutStore>().Read(reader => reader.Find(workspace)!, cancellation);
        GitRepository repository = await Assert.That(stored.Repositories).HasSingleItem();
        await Assert.That(repository.Id).IsEqualTo(candidate.Id);
        await Assert.That(repository.Origin).IsEqualTo(RepositoryOrigin.GitHub);
        await Assert.That(repository.Assignment!.CheckoutName).IsEqualTo("pricing");
        await Assert.That(stored.Workspace.CheckoutPath(candidate.Id)).IsEqualTo(layout.MainCheckoutPath("pricing"));
        RepositoryRemote remote = await Assert.That(repository.Remotes).HasSingleItem();
        await Assert.That(remote.CloneUrl).IsEqualTo(new Uri(CloneAddress));
        await Assert.That(remote.HostedTarget!.ConnectionId).IsEqualTo(connection);
        await Assert.That(remote.HostedTarget.Identity).IsEqualTo(new RepositoryIdentity("github", Organization, NativeId));
    }

    /// <summary>
    /// Linking a released repository again reuses its identity under the new checkout name, with the remote the use case refreshed first.
    /// </summary>
    [Test]
    public async Task AddAssignment_RetainedRepository_ReusesItsIdentityUnderTheNewCheckoutName()
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, WorkspaceLayout layout) = Register(host, "one", cancellation);
        Guid connection = Connect(host, workspace, cancellation);
        IWorkspaceCheckoutStore store = host.GetRequiredService<IWorkspaceCheckoutStore>();
        Guid original = Link(store, workspace, HostedCandidate(connection, NativeId), "pricing", cancellation);
        Release(store, workspace, original, cancellation);
        const string renamed = "energy/renamed-pricing";

        // Act
        Guid relinked = store.Write(writer =>
        {
            WorkspaceCheckouts loaded = writer.Find(workspace)!;
            GitRepository candidate = HostedCandidate(connection, NativeId, renamed);
            RepositoryRemote origin = candidate.PrimaryRemote!;
            GitRepository retained = writer.SharingRemote(candidate).Single();
            retained.TryRefreshHostedRemote(origin.CloneUrl, Endpoint(connection), renamed, origin.HostedTarget!.Identity!);
            writer.SaveRemotes(retained);
            loaded.Workspace.Link(retained, "renamed-pricing");
            writer.AddAssignment(retained);
            return retained.Id;
        }, cancellation);

        // Assert
        await Assert.That(relinked).IsEqualTo(original);
        (WorkspaceCheckouts stored, GitRepository[] sharing) = store.Read(reader =>
            (reader.Find(workspace)!, reader.SharingRemote(HostedCandidate(connection, NativeId))), cancellation);
        GitRepository repository = await Assert.That(stored.Repositories).HasSingleItem();
        await Assert.That(repository.Id).IsEqualTo(original);
        await Assert.That(repository.Assignment!.CheckoutName).IsEqualTo("renamed-pricing");
        await Assert.That(stored.Workspace.CheckoutPath(original)).IsEqualTo(layout.MainCheckoutPath("renamed-pricing"));
        RepositoryRemote remote = await Assert.That(repository.Remotes).HasSingleItem();
        await Assert.That(remote.CloneUrl).IsEqualTo(new Uri("https://github.com/" + renamed + ".git"));
        await Assert.That(remote.HostedTarget!.RepositoryLocator).IsEqualTo(renamed);
        await Assert.That(await Assert.That(sharing).HasSingleItem()).IsSameReferenceAs(repository);
    }

    /// <summary>
    /// One write cannot remove the assignment of a repository and store it again: the refusal is plain, and nothing is stored.
    /// </summary>
    [Test]
    public async Task AddAssignment_AssignmentRemovedInTheSameWrite_IsRefusedAndStoresNothing()
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, _) = Register(host, "one", cancellation);
        IWorkspaceCheckoutStore store = host.GetRequiredService<IWorkspaceCheckoutStore>();
        Guid linked = Link(store, workspace, Candidate(CloneAddress), "pricing", cancellation);

        // Act
        Func<bool> act = () => store.Write(writer =>
        {
            WorkspaceCheckouts loaded = writer.Find(workspace)!;
            GitRepository repository = loaded.Find(linked)!;
            WorkspaceRepository assignment = repository.Assignment!;
            loaded.Workspace.UnassignRepository(repository);
            writer.RemoveAssignment(assignment);
            loaded.Workspace.Link(repository, "renamed");
            writer.AddAssignment(repository);
            return true;
        }, cancellation);

        // Assert
        await Assert.That(act).ThrowsExactly<InvalidOperationException>();
        GitRepository kept = await Assert.That(store.Read(reader => reader.Find(workspace)!.Repositories, cancellation)).HasSingleItem();
        await Assert.That(kept.Id).IsEqualTo(linked);
        await Assert.That(kept.Assignment!.CheckoutName).IsEqualTo("pricing");
    }

    /// <summary>
    /// Adopting the clone in the workspace folder forgets the external path of the checkout.
    /// </summary>
    [Test]
    public async Task SavePlacement_AdoptedExternalCheckout_ForgetsTheStoredPath()
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, WorkspaceLayout layout) = Register(host, "one", cancellation, external: true);
        IWorkspaceCheckoutStore store = host.GetRequiredService<IWorkspaceCheckoutStore>();

        // Act
        Guid adopted = store.Write(writer =>
        {
            WorkspaceCheckouts loaded = writer.Find(workspace)!;
            GitRepository repository = loaded.Repositories.Single();
            writer.SavePlacement(loaded.Workspace.Adopt(repository.Id));
            return repository.Id;
        }, cancellation);

        // Assert
        WorkspaceCheckouts stored = store.Read(reader => reader.Find(workspace)!, cancellation);
        WorkspaceRepository assignment = (await Assert.That(stored.Repositories).HasSingleItem()).Assignment!;
        await Assert.That(assignment.RepositoryId).IsEqualTo(adopted);
        await Assert.That(assignment.CheckoutName).IsEqualTo("pricing");
        await Assert.That(assignment.Placement.IsManaged).IsTrue();
        await Assert.That(assignment.Placement.ExternalPath).IsNull();
        await Assert.That(stored.Workspace.CheckoutPath(adopted)).IsEqualTo(layout.MainCheckoutPath("pricing"));
    }

    /// <summary>
    /// Releasing a checkout removes the assignment only: the repository and its remotes stay for a later link.
    /// </summary>
    [Test]
    public async Task RemoveAssignment_ReleasedCheckout_KeepsTheRepositoryAndItsRemotes()
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, _) = Register(host, "one", cancellation);
        Guid connection = Connect(host, workspace, cancellation);
        IWorkspaceCheckoutStore store = host.GetRequiredService<IWorkspaceCheckoutStore>();
        Guid linked = Link(store, workspace, HostedCandidate(connection, NativeId), "pricing", cancellation);

        // Act
        Release(store, workspace, linked, cancellation);

        // Assert
        (WorkspaceCheckouts stored, GitRepository[] sharing) = store.Read(reader =>
            (reader.Find(workspace)!, reader.SharingRemote(HostedCandidate(connection, NativeId))), cancellation);
        await Assert.That(stored.Repositories).IsEmpty();
        GitRepository retained = await Assert.That(sharing).HasSingleItem();
        await Assert.That(retained.Id).IsEqualTo(linked);
        await Assert.That(retained.Assignment).IsNull();
        RepositoryRemote remote = await Assert.That(retained.Remotes).HasSingleItem();
        await Assert.That(remote.CloneUrl).IsEqualTo(new Uri(CloneAddress));
        await Assert.That(remote.HostedTarget!.Identity).IsEqualTo(new RepositoryIdentity("github", Organization, NativeId));
    }

    /// <summary>
    /// A refreshed repository gets its hosted remote after the remote it had, and a later rename takes that remote's place.
    /// </summary>
    [Test]
    public async Task SaveRemotes_RefreshedHostedRemote_AppendsItThenFollowsARenameInPlace()
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, _) = Register(host, "one", cancellation);
        Guid connection = Connect(host, workspace, cancellation);
        IWorkspaceCheckoutStore store = host.GetRequiredService<IWorkspaceCheckoutStore>();
        Guid tracked = Link(store, workspace, Candidate("https://example.test/pricing.git"), "pricing", cancellation);
        var identity = new RepositoryIdentity("github", Organization, NativeId);
        const string renamed = "energy/renamed-pricing";

        // Act
        bool appended = Refresh(Locator);
        IReadOnlyList<RepositoryRemote> afterAppend = store.Read(reader => reader.Find(workspace)!.Find(tracked)!.Remotes, cancellation);
        bool followed = Refresh(renamed);
        IReadOnlyList<RepositoryRemote> afterRename = store.Read(reader => reader.Find(workspace)!.Find(tracked)!.Remotes, cancellation);

        // Assert
        await Assert.That(appended).IsTrue();
        await Assert.That(afterAppend.Count).IsEqualTo(2);
        await Assert.That(afterAppend[0].CloneUrl).IsEqualTo(new Uri("https://example.test/pricing.git"));
        await Assert.That(afterAppend[0].HostedTarget).IsNull();
        await Assert.That(afterAppend[1].CloneUrl).IsEqualTo(new Uri(CloneAddress));
        await Assert.That(afterAppend[1].HostedTarget!.RepositoryLocator).IsEqualTo(Locator);
        await Assert.That(afterAppend[1].HostedTarget!.Identity).IsEqualTo(identity);
        await Assert.That(followed).IsTrue();
        await Assert.That(afterRename.Count).IsEqualTo(2);
        await Assert.That(afterRename[0].CloneUrl).IsEqualTo(new Uri("https://example.test/pricing.git"));
        await Assert.That(afterRename[0].HostedTarget).IsNull();
        await Assert.That(afterRename[1].CloneUrl).IsEqualTo(new Uri("https://github.com/" + renamed + ".git"));
        await Assert.That(afterRename[1].HostedTarget!.ConnectionId).IsEqualTo(connection);
        await Assert.That(afterRename[1].HostedTarget!.RepositoryLocator).IsEqualTo(renamed);
        await Assert.That(afterRename[1].HostedTarget!.Identity).IsEqualTo(identity);

        bool Refresh(string locator) => store.Write(writer =>
        {
            GitRepository repository = writer.Find(workspace)!.Find(tracked)!;
            bool refreshed = repository.TryRefreshHostedRemote(new Uri("https://github.com/" + locator + ".git"), Endpoint(connection), locator, identity);
            writer.SaveRemotes(repository);
            return refreshed;
        }, cancellation);
    }

    /// <summary>
    /// A hosted remote that was retained before its identity was resolved keeps its place and stays unresolved when the remotes are stored.
    /// </summary>
    [Test]
    public async Task SaveRemotes_UnresolvedHostedRemote_StaysWithoutAnIdentity()
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, _) = Register(host, "one", cancellation, external: true);
        Guid connection = Connect(host, workspace, cancellation);
        IWorkspaceCheckoutStore store = host.GetRequiredService<IWorkspaceCheckoutStore>();
        Guid external = store.Read(reader => reader.Find(workspace)!.Repositories.Single().Id, cancellation);
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            db.InsertRemote(external.ToString("D"), 0, WorkspaceCatalogScope.OrganizationId.ToString("D"), CloneAddress,
                connection.ToString("D"), Locator, null);
        }

        // Act
        store.Write(writer =>
        {
            GitRepository repository = writer.Find(workspace)!.Find(external)!;
            repository.LinkRemote(new Uri("https://example.test/mirror.git"));
            writer.SaveRemotes(repository);
            return true;
        }, cancellation);

        // Assert
        IReadOnlyList<RepositoryRemote> remotes = store.Read(reader => reader.Find(workspace)!.Find(external)!.Remotes, cancellation);
        await Assert.That(remotes.Count).IsEqualTo(2);
        await Assert.That(remotes[0].CloneUrl).IsEqualTo(new Uri(CloneAddress));
        await Assert.That(remotes[0].HostedTarget!.ConnectionId).IsEqualTo(connection);
        await Assert.That(remotes[0].HostedTarget!.RepositoryLocator).IsEqualTo(Locator);
        await Assert.That(remotes[0].HostedTarget!.Identity).IsNull();
        await Assert.That(remotes[1].CloneUrl).IsEqualTo(new Uri("https://example.test/mirror.git"));
        await Assert.That(remotes[1].HostedTarget).IsNull();
    }

    /// <summary>
    /// A use case that stops with an error after staging its changes leaves storage as it was.
    /// </summary>
    [Test]
    public async Task Write_UseCaseThrowsAfterStaging_StoresNothing()
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, _) = Register(host, "one", cancellation, external: true);
        IWorkspaceCheckoutStore store = host.GetRequiredService<IWorkspaceCheckoutStore>();

        // Act
        Func<bool> act = () => store.Write<bool>(writer =>
        {
            WorkspaceCheckouts loaded = writer.Find(workspace)!;
            GitRepository external = loaded.Repositories.Single();
            external.LinkRemote(new Uri("https://example.test/mirror.git"));
            writer.SaveRemotes(external);
            GitRepository candidate = Candidate(CloneAddress);
            loaded.Workspace.Link(candidate, "billing");
            writer.AddAssignment(candidate);
            writer.SavePlacement(loaded.Workspace.Adopt(loaded.Repositories.Single().Id));
            throw new InvalidOperationException("The use case stopped.");
        }, cancellation);

        // Assert
        await Assert.That(act).ThrowsExactly<InvalidOperationException>();
        (WorkspaceCheckouts stored, GitRepository[] sharing) = store.Read(reader =>
            (reader.Find(workspace)!, reader.SharingRemote(Candidate(CloneAddress))), cancellation);
        GitRepository kept = await Assert.That(stored.Repositories).HasSingleItem();
        await Assert.That(kept.Remotes).IsEmpty();
        await Assert.That(kept.Assignment!.Placement.ExternalPath).IsEqualTo(ExternalPath("one"));
        await Assert.That(sharing).IsEmpty();
    }

    /// <summary>
    /// A connection is handed out as the domain's endpoint only to a workspace that is linked to it and within the limit.
    /// </summary>
    [Test]
    public async Task FindConnection_LinkedAndUnlinkedWorkspaces_ReturnsTheEndpointOnlyForTheLinkedOne()
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid linked, _) = Register(host, "one", cancellation);
        (Guid unlinked, _) = Register(host, "two", cancellation);
        Guid connection = Connect(host, linked, cancellation);
        IWorkspaceCheckoutStore store = host.GetRequiredService<IWorkspaceCheckoutStore>();
        await using ServiceProvider limited = Compose(path, WorkspaceAccess.Only(unlinked));

        // Act
        ProviderConnection? found = store.Read(reader => reader.FindConnection(linked, connection), cancellation);
        ProviderConnection? notLinked = store.Read(reader => reader.FindConnection(unlinked, connection), cancellation);
        ProviderConnection? unknown = store.Read(reader => reader.FindConnection(linked, Guid.NewGuid()), cancellation);
        ProviderConnection? outsideTheLimit = limited.GetRequiredService<IWorkspaceCheckoutStore>()
            .Read(reader => reader.FindConnection(linked, connection), cancellation);

        // Assert
        await Assert.That(found).IsNotNull();
        await Assert.That(found!.Id).IsEqualTo(connection);
        await Assert.That(found.OrganizationId).IsEqualTo(WorkspaceCatalogScope.OrganizationId);
        await Assert.That(found.Provider).IsEqualTo(RemoteProvider.GitHub);
        await Assert.That(found.ServiceUrl).IsEqualTo(new Uri("https://github.com"));
        await Assert.That(notLinked).IsNull();
        await Assert.That(unknown).IsNull();
        await Assert.That(outsideTheLimit).IsNull();
    }

    /// <summary>
    /// A retained remote that the repository refuses is reported as a storage read failure, not as a caller's mistake.
    /// </summary>
    [Test]
    public async Task Find_RetainedRemoteAddressIsRefused_FailsAsAStorageReadFailure()
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, _) = Register(host, "one", cancellation, external: true);
        IWorkspaceCheckoutStore store = host.GetRequiredService<IWorkspaceCheckoutStore>();
        Guid external = store.Read(reader => reader.Find(workspace)!.Repositories.Single().Id, cancellation);
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            db.InsertRemote(external.ToString("D"), 0, WorkspaceCatalogScope.OrganizationId.ToString("D"), "http://example.test/pricing.git",
                null, null, null);
        }

        // Act
        Func<WorkspaceCheckouts?> act = () => store.Read(reader => reader.Find(workspace), cancellation);

        // Assert
        WorkspaceStorageException? failure = await Assert.That(act).ThrowsExactly<WorkspaceStorageException>();
        await Assert.That(failure!.ReadFailure).IsTrue();
        await Assert.That(failure.OutcomeUnknown).IsFalse();
        await Assert.That(failure.InnerException).IsTypeOf<InvalidDataException>();
        await Assert.That(failure.InnerException!.InnerException).IsTypeOf<WorkspaceRuleException>();
    }

    /// <summary>
    /// A host that opens the database later reads every field of a retained operation, its heartbeat to the tick and its failure.
    /// </summary>
    [Test]
    public async Task Operations_SavedByOneHost_AreReadByAnotherWithEveryField()
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, _) = Register(host, "one", cancellation);
        IWorkspaceCheckoutStore store = host.GetRequiredService<IWorkspaceCheckoutStore>();
        var clone = CheckoutOperation.Begin(workspace, "Pricing", CheckoutOperationKind.Link, CloneAddress, s_hostId, s_started);
        clone.Fail("The clone of energy/pricing failed: the remote refused the credentials.", s_started.AddTicks(7));
        var change = CheckoutOperation.Begin(workspace, "Billing", CheckoutOperationKind.Change, null, s_otherHostId, s_started.AddTicks(3));
        store.Write(writer =>
        {
            writer.Save(clone);
            writer.Save(change);
            return true;
        }, cancellation);
        await using ServiceProvider reopened = Compose(path, WorkspaceAccess.Unrestricted);

        // Act
        CheckoutOperation[] read = reopened.GetRequiredService<IWorkspaceCheckoutStore>().Read(reader => reader.Operations(workspace), cancellation);

        // Assert
        await Assert.That(read.Length).IsEqualTo(2);
        CheckoutOperation billing = read[0];
        await Assert.That(billing.Id).IsEqualTo(change.Id);
        await Assert.That(billing.WorkspaceId).IsEqualTo(workspace);
        await Assert.That(billing.CheckoutName).IsEqualTo("Billing");
        await Assert.That(billing.Kind).IsEqualTo(CheckoutOperationKind.Change);
        await Assert.That(billing.Subject).IsNull();
        await Assert.That(billing.HostId).IsEqualTo(s_otherHostId);
        await Assert.That(billing.Heartbeat.UtcTicks).IsEqualTo(s_started.AddTicks(3).UtcTicks);
        await Assert.That(billing.Failure).IsNull();
        CheckoutOperation pricing = read[1];
        await Assert.That(pricing.Id).IsEqualTo(clone.Id);
        await Assert.That(pricing.WorkspaceId).IsEqualTo(workspace);
        await Assert.That(pricing.CheckoutName).IsEqualTo("Pricing");
        await Assert.That(pricing.CheckoutNameKey).IsEqualTo("PRICING");
        await Assert.That(pricing.Kind).IsEqualTo(CheckoutOperationKind.Link);
        await Assert.That(pricing.Subject).IsEqualTo(CloneAddress);
        await Assert.That(pricing.HostId).IsEqualTo(s_hostId);
        await Assert.That(pricing.Heartbeat).IsEqualTo(s_started.AddTicks(7));
        await Assert.That(pricing.Heartbeat.UtcTicks).IsEqualTo(s_started.AddTicks(7).UtcTicks);
        await Assert.That(pricing.Failure).IsEqualTo("The clone of energy/pricing failed: the remote refused the credentials.");
    }

    /// <summary>
    /// A renewal and a failure of a retained operation reach storage through Save.
    /// </summary>
    [Test]
    public async Task Save_RenewedAndThenFailedOperation_StoresItsHeartbeatAndFailure()
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, _) = Register(host, "one", cancellation);
        IWorkspaceCheckoutStore store = host.GetRequiredService<IWorkspaceCheckoutStore>();
        store.Write(writer =>
        {
            writer.Save(CheckoutOperation.Begin(workspace, "pricing", CheckoutOperationKind.Link, CloneAddress, s_hostId, s_started));
            return true;
        }, cancellation);
        DateTimeOffset renewed = s_started.AddSeconds(20).AddTicks(1);
        DateTimeOffset failed = s_started.AddSeconds(40).AddTicks(2);

        // Act
        store.Write(writer =>
        {
            CheckoutOperation operation = writer.Operations(workspace).Single();
            operation.Renew(renewed);
            writer.Save(operation);
            return true;
        }, cancellation);
        CheckoutOperation afterRenewal = store.Read(reader => reader.Operations(workspace).Single(), cancellation);
        store.Write(writer =>
        {
            CheckoutOperation operation = writer.Operations(workspace).Single();
            operation.Fail("The remote is gone.", failed);
            writer.Save(operation);
            return true;
        }, cancellation);
        CheckoutOperation afterFailure = store.Read(reader => reader.Operations(workspace).Single(), cancellation);

        // Assert
        await Assert.That(afterRenewal.Heartbeat.UtcTicks).IsEqualTo(renewed.UtcTicks);
        await Assert.That(afterRenewal.Failure).IsNull();
        await Assert.That(afterFailure.Heartbeat.UtcTicks).IsEqualTo(failed.UtcTicks);
        await Assert.That(afterFailure.Failure).IsEqualTo("The remote is gone.");
        await Assert.That(afterFailure.Id).IsEqualTo(afterRenewal.Id);
    }

    /// <summary>
    /// A removed operation is gone for every later operation, and its checkout name can be taken again.
    /// </summary>
    [Test]
    public async Task Remove_RetainedOperation_FreesTheCheckoutName()
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, _) = Register(host, "one", cancellation);
        IWorkspaceCheckoutStore store = host.GetRequiredService<IWorkspaceCheckoutStore>();
        Begin(store, workspace, "pricing", cancellation);

        // Act
        CheckoutOperation[] withinTheWrite = store.Write(writer =>
        {
            writer.Remove(writer.Operations(workspace).Single());
            return writer.Operations(workspace);
        }, cancellation);
        CheckoutOperation[] afterRemoval = store.Read(reader => reader.Operations(workspace), cancellation);
        Guid next = Begin(store, workspace, "PRICING", cancellation);

        // Assert
        await Assert.That(withinTheWrite).IsEmpty();
        await Assert.That(afterRemoval).IsEmpty();
        CheckoutOperation taken = await Assert.That(store.Read(reader => reader.Operations(workspace), cancellation)).HasSingleItem();
        await Assert.That(taken!.Id).IsEqualTo(next);
    }

    /// <summary>
    /// One write removes the retained operation of a checkout name and stores a new one for the same name key,
    /// which needs the delete to reach SQLite before the insert under the unique name key.
    /// </summary>
    [Test]
    public async Task Write_RemoveAndSaveOfTheSameNameKey_ReplacesTheOperation()
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, _) = Register(host, "one", cancellation);
        IWorkspaceCheckoutStore store = host.GetRequiredService<IWorkspaceCheckoutStore>();
        Guid retained = Begin(store, workspace, "pricing", cancellation);
        var replacement = CheckoutOperation.Begin(workspace, "Pricing", CheckoutOperationKind.Clone, CloneAddress, s_otherHostId,
            s_started.AddMinutes(5));

        // Act
        (bool sameInstances, CheckoutOperation[] withinTheWrite) = store.Write(writer =>
        {
            CheckoutOperation[] first = writer.Operations(workspace);
            bool same = ReferenceEquals(first.Single(), writer.Operations(workspace).Single());
            writer.Remove(first.Single());
            writer.Save(replacement);
            return (same, writer.Operations(workspace));
        }, cancellation);
        CheckoutOperation[] stored = store.Read(reader => reader.Operations(workspace), cancellation);

        // Assert
        await Assert.That(sameInstances).IsTrue();
        CheckoutOperation listed = await Assert.That(withinTheWrite).HasSingleItem();
        await Assert.That(listed).IsSameReferenceAs(replacement);
        CheckoutOperation kept = await Assert.That(stored).HasSingleItem();
        await Assert.That(kept!.Id).IsEqualTo(replacement.Id);
        await Assert.That(kept.Id).IsNotEqualTo(retained);
        await Assert.That(kept.CheckoutName).IsEqualTo("Pricing");
        await Assert.That(kept.Kind).IsEqualTo(CheckoutOperationKind.Clone);
        await Assert.That(kept.HostId).IsEqualTo(s_otherHostId);
    }

    /// <summary>
    /// Two operations for one checkout name key in one workspace are refused when the write commits, and nothing of that write is stored.
    /// </summary>
    [Test]
    public async Task Write_TwoOperationsWithTheSameNameKey_IsRefusedAndStoresNothing()
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, _) = Register(host, "one", cancellation);
        IWorkspaceCheckoutStore store = host.GetRequiredService<IWorkspaceCheckoutStore>();

        // Act
        Func<bool> act = () => store.Write(writer =>
        {
            writer.Save(CheckoutOperation.Begin(workspace, "billing", CheckoutOperationKind.Change, null, s_hostId, s_started));
            writer.Save(CheckoutOperation.Begin(workspace, "pricing", CheckoutOperationKind.Change, null, s_hostId, s_started));
            writer.Save(CheckoutOperation.Begin(workspace, "PRICING", CheckoutOperationKind.Change, null, s_hostId, s_started));
            return true;
        }, cancellation);

        // Assert
        WorkspaceStorageException? failure = await Assert.That(act).ThrowsExactly<WorkspaceStorageException>();
        await Assert.That(failure!.OutcomeUnknown).IsFalse();
        await Assert.That(store.Read(reader => reader.Operations(workspace), cancellation)).IsEmpty();
    }

    /// <summary>
    /// A checkout name key is unique per workspace, so two workspaces each retain an operation for the same name.
    /// </summary>
    [Test]
    public async Task Save_SameNameKeyInTwoWorkspaces_StoresBoth()
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid first, _) = Register(host, "one", cancellation);
        (Guid second, _) = Register(host, "two", cancellation);
        IWorkspaceCheckoutStore store = host.GetRequiredService<IWorkspaceCheckoutStore>();

        // Act
        Guid inFirst = Begin(store, first, "pricing", cancellation);
        Guid inSecond = Begin(store, second, "Pricing", cancellation);

        // Assert
        CheckoutOperation firstOperation = await Assert.That(store.Read(reader => reader.Operations(first), cancellation)).HasSingleItem();
        CheckoutOperation secondOperation = await Assert.That(store.Read(reader => reader.Operations(second), cancellation)).HasSingleItem();
        await Assert.That(firstOperation!.Id).IsEqualTo(inFirst);
        await Assert.That(secondOperation!.Id).IsEqualTo(inSecond);
    }

    /// <summary>
    /// A host limited to one workspace lists no operation of another workspace and cannot store one for it.
    /// </summary>
    [Test]
    public async Task Operations_WorkspaceOutsideTheLimit_ListsNothingAndRefusesANewOperation()
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid permitted, _) = Register(host, "one", cancellation);
        (Guid hidden, _) = Register(host, "two", cancellation);
        Begin(host.GetRequiredService<IWorkspaceCheckoutStore>(), hidden, "pricing", cancellation);
        await using ServiceProvider limited = Compose(path, WorkspaceAccess.Only(permitted));
        IWorkspaceCheckoutStore store = limited.GetRequiredService<IWorkspaceCheckoutStore>();

        // Act
        CheckoutOperation[] read = store.Read(reader => reader.Operations(hidden), cancellation);
        CheckoutOperation[] readInWrite = store.Write(writer => writer.Operations(hidden), cancellation);
        Func<bool> act = () => store.Write(writer =>
        {
            writer.Save(CheckoutOperation.Begin(hidden, "billing", CheckoutOperationKind.Change, null, s_hostId, s_started));
            return true;
        }, cancellation);

        // Assert
        await Assert.That(read).IsEmpty();
        await Assert.That(readInWrite).IsEmpty();
        await Assert.That(act).ThrowsExactly<InvalidOperationException>();
        CheckoutOperation kept = await Assert.That(host.GetRequiredService<IWorkspaceCheckoutStore>()
            .Read(reader => reader.Operations(hidden), cancellation)).HasSingleItem();
        await Assert.That(kept!.CheckoutName).IsEqualTo("pricing");
    }

    /// <summary>
    /// A retained operation that the domain refuses is reported as a storage read failure, not as a caller's mistake.
    /// </summary>
    /// <param name="name">The stored checkout name.</param>
    /// <param name="kind">The stored kind name.</param>
    /// <param name="subject">The stored subject.</param>
    /// <param name="failure">The stored failure.</param>
    [Test]
    [Arguments(" ", "Link", CloneAddress, null)]
    [Arguments("pricing", "Change", null, "A change retains no failure.")]
    [Arguments("pricing", "Clone", null, null)]
    public async Task Operations_RetainedOperationIsRefused_FailsAsAStorageReadFailure(string name, string kind, string? subject, string? failure)
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, _) = Register(host, "one", cancellation);
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            db.InsertCheckoutOperation(Guid.NewGuid().ToString("D"), workspace.ToString("D"), WorkspaceCatalogScope.OrganizationId.ToString("D"),
                name, name.ToUpperInvariant(), kind, subject, s_hostId.ToString("D"), s_started.UtcTicks, failure);
        }

        IWorkspaceCheckoutStore store = host.GetRequiredService<IWorkspaceCheckoutStore>();

        // Act
        Func<CheckoutOperation[]> act = () => store.Read(reader => reader.Operations(workspace), cancellation);

        // Assert
        WorkspaceStorageException? error = await Assert.That(act).ThrowsExactly<WorkspaceStorageException>();
        await Assert.That(error!.ReadFailure).IsTrue();
        await Assert.That(error.InnerException).IsTypeOf<InvalidDataException>();
        await Assert.That(error.InnerException!.InnerException).IsTypeOf<WorkspaceRuleException>();
    }

    /// <summary>
    /// The operations of a workspace are listed by checkout name key, also with one this write has just saved.
    /// </summary>
    [Test]
    public async Task Operations_SeveralNames_AreOrderedByNameKey()
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, _) = Register(host, "one", cancellation);
        IWorkspaceCheckoutStore store = host.GetRequiredService<IWorkspaceCheckoutStore>();
        Begin(store, workspace, "zeta", cancellation);
        Begin(store, workspace, "Alpha", cancellation);

        // Act
        string[] withinTheWrite = store.Write(writer =>
        {
            writer.Operations(workspace);
            writer.Save(CheckoutOperation.Begin(workspace, "beta", CheckoutOperationKind.Change, null, s_hostId, s_started));
            return writer.Operations(workspace).Select(operation => operation.CheckoutName).ToArray();
        }, cancellation);
        string[] stored = store.Read(reader => reader.Operations(workspace).Select(operation => operation.CheckoutName).ToArray(), cancellation);

        // Assert
        await Assert.That(withinTheWrite).IsEquivalentTo(new[] { "Alpha", "beta", "zeta" }, CollectionOrdering.Matching);
        await Assert.That(stored).IsEquivalentTo(new[] { "Alpha", "beta", "zeta" }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// A use case that saves and removes operations and then stops with an error leaves the operations as they were.
    /// </summary>
    [Test]
    public async Task Write_UseCaseThrowsAfterStagingOperations_StoresNothing()
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, _) = Register(host, "one", cancellation);
        IWorkspaceCheckoutStore store = host.GetRequiredService<IWorkspaceCheckoutStore>();
        Guid retained = Begin(store, workspace, "pricing", cancellation);

        // Act
        Func<bool> act = () => store.Write<bool>(writer =>
        {
            CheckoutOperation operation = writer.Operations(workspace).Single();
            operation.Renew(s_started.AddSeconds(30));
            writer.Save(operation);
            writer.Save(CheckoutOperation.Begin(workspace, "billing", CheckoutOperationKind.Change, null, s_hostId, s_started));
            writer.Remove(operation);
            throw new InvalidOperationException("The use case stopped.");
        }, cancellation);

        // Assert
        await Assert.That(act).ThrowsExactly<InvalidOperationException>();
        CheckoutOperation kept = await Assert.That(store.Read(reader => reader.Operations(workspace), cancellation)).HasSingleItem();
        await Assert.That(kept!.Id).IsEqualTo(retained);
        await Assert.That(kept.Heartbeat.UtcTicks).IsEqualTo(s_started.UtcTicks);
    }

    /// <summary>
    /// Only an operation that this write handed out or added can be stored again or removed.
    /// </summary>
    [Test]
    public async Task SaveAndRemove_OperationFromAnotherWrite_AreRefused()
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, _) = Register(host, "one", cancellation);
        IWorkspaceCheckoutStore store = host.GetRequiredService<IWorkspaceCheckoutStore>();
        Begin(store, workspace, "pricing", cancellation);
        CheckoutOperation elsewhere = store.Read(reader => reader.Operations(workspace).Single(), cancellation);

        // Act
        Func<bool> remove = () => store.Write(writer =>
        {
            writer.Remove(elsewhere);
            return true;
        }, cancellation);
        Func<bool> save = () => store.Write(writer =>
        {
            writer.Operations(workspace);
            writer.Save(elsewhere);
            return true;
        }, cancellation);

        // Assert
        await Assert.That(remove).ThrowsExactly<InvalidOperationException>();
        await Assert.That(save).ThrowsExactly<InvalidOperationException>();
        await Assert.That(store.Read(reader => reader.Operations(workspace), cancellation)).HasSingleItem();
    }

    /// <summary>
    /// A later host completes a sealed publication, but refuses a replacement Git directory even with the same origin.
    /// </summary>
    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    public async Task Sync_InterruptedLink_RequiresTheOriginalGitDirectoryAndConfiguration(bool replaced, bool repointed,
        CancellationToken cancellationToken)
    {
        const string renamed = "energy/renamed-pricing";
        const string name = "pricing";
        using var origin = new GitCheckoutFixture();
        await origin.CommitAsync("application.txt", "initial\r\n", cancellationToken);
        string database = await PrepareAsync(cancellationToken);
        var files = new WorkspaceCheckoutFiles();
        var writer = new GitCheckoutWriter(files);
        var operationId = Guid.NewGuid();
        Guid workspace;
        WorkspaceLayout layout;
        GitRepository original;
        CheckoutLinkIntent intent = null!;
        await using (ServiceProvider firstHost = Compose(database, WorkspaceAccess.Unrestricted))
        {
            (workspace, layout) = Register(firstHost, "recovery", cancellationToken);
            Guid connection = Connect(firstHost, workspace, cancellationToken);
            original = HostedCandidate(connection, NativeId);
            IWorkspaceCheckoutStore store = firstHost.GetRequiredService<IWorkspaceCheckoutStore>();
            _ = Link(store, workspace, original, name, cancellationToken);
            Release(store, workspace, original.Id, cancellationToken);

            // Stop after the atomic rename, with the old lease and pending assignment still in SQLite.
            await writer.CloneAsync(layout, name, new Uri(origin.Path), operationId, cancellationToken, publish =>
            {
                intent = new(operationId, workspace, name, layout.Folder, original.Id, true, connection,
                    new("github", Organization, NativeId), new($"https://github.com/{renamed}.git"), renamed, null,
                    files.SealClone(layout, operationId));
                store.Write(session =>
                {
                    session.Save(CheckoutOperation.Begin(workspace, name, CheckoutOperationKind.Link, renamed, s_hostId,
                        DateTimeOffset.UtcNow - CheckoutOperation.Lease - TimeSpan.FromSeconds(1), operationId));
                    session.AddLink(intent);
                    return true;
                }, cancellationToken);
                publish();
            });
        }

        string checkout = layout.MainCheckoutPath(name);
        string metadata = Path.Combine(checkout, ".git");
        FileInfo config = new(Path.Combine(metadata, "config"));
        if (replaced)
        {
            const string replacement = "replacement";
            await writer.CloneAsync(layout, replacement, new Uri(origin.Path), Guid.NewGuid(), cancellationToken);
            Directory.Move(metadata, Path.Combine(_directory.Path, "original-git"));
            Directory.Move(Path.Combine(layout.MainCheckoutPath(replacement), ".git"), metadata);
        }

        if (repointed)
        {
            await origin.GitAsync(["-C", checkout, "remote", "set-url", "origin", "https://github.com/energy/replacement.git"], cancellationToken);
        }

        string configBeforeSync = await File.ReadAllTextAsync(config.FullName, cancellationToken);
        await using ServiceProvider secondHost = Compose(database, WorkspaceAccess.Unrestricted);
        await using var runner = new CheckoutOperationRunner();
        IWorkspaceCheckoutStore reopened = secondHost.GetRequiredService<IWorkspaceCheckoutStore>();
        var operations = new CheckoutOperations(reopened, files, runner, TimeProvider.System);
        var sync = new RepositorySync(reopened, files, new GitOriginQueryService(), operations);

        RepositorySyncResult result = await sync.SyncAsync(workspace, cancellationToken);

        await Assert.That(await File.ReadAllTextAsync(config.FullName, cancellationToken)).IsEqualTo(configBeforeSync);
        WorkspaceCheckouts assigned = reopened.Read(reader => reader.Find(workspace)!, cancellationToken);
        CheckoutLinkIntent[] pending = reopened.Read(reader => reader.Links(workspace), cancellationToken);
        if (replaced || repointed)
        {
            await Assert.That(result.Linked).IsEmpty();
            await Assert.That(result.Skipped.Single().CheckoutName).IsEqualTo(name);
            await Assert.That(result.Skipped.Single().Message).Contains("could not verify");
            await Assert.That(assigned.Repositories).IsEmpty();
            await Assert.That(pending.Single()).IsEqualTo(intent);
            GitRepository stillRetained = reopened.Read(reader => reader.SharingRemote(original).Single(), cancellationToken);
            await Assert.That(stillRetained.Id).IsEqualTo(original.Id);
            await Assert.That(stillRetained.PrimaryRemote!.CloneUrl.AbsoluteUri).IsEqualTo(CloneAddress);
            await Assert.That(secondHost.GetRequiredService<IWorkspaceFolderStorage>().Save(workspace, null, cancellationToken)).IsEqualTo(WorkspaceFolderSaveOutcome.CheckoutWorkPending);
        }
        else
        {
            await Assert.That(result.Linked.Single()).IsEqualTo(name);
            await Assert.That(result.Skipped).IsEmpty();
            await Assert.That(pending).IsEmpty();
            GitRepository recovered = assigned.Repositories.Single();
            await Assert.That(recovered.Id).IsEqualTo(original.Id);
            await Assert.That(recovered.PrimaryRemote!.HostedTarget!.RepositoryLocator).IsEqualTo(renamed);
        }
    }

    /// <summary>
    /// A second SQLite writer can commit while cleanup of either stage still owns the checkout name.
    /// </summary>
    [Test]
    [Property("Requirement", "workspace-checkout-operation-lifetime")]
    public async Task RemovingStages_AllowsAnIndexWriteButFencesTheCheckout(CancellationToken cancellationToken)
    {
        string path = await PrepareAsync(cancellationToken);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, WorkspaceLayout layout) = Register(host, "cleanup", cancellationToken);
        Directory.CreateDirectory(layout.Folder);
        IWorkspaceCheckoutStore store = host.GetRequiredService<IWorkspaceCheckoutStore>();
        var abandoned = CheckoutOperation.Begin(workspace, "billing", CheckoutOperationKind.Clone, CloneAddress, s_hostId,
            DateTimeOffset.UtcNow - CheckoutOperation.Lease - TimeSpan.FromSeconds(1));
        store.Write(writer =>
        {
            writer.Save(abandoned);
            return true;
        }, cancellationToken);

        var services = new ServiceCollection();
        services.AddWorkspacePersistence(path, WorkspaceAccess.Unrestricted);
        services.AddIndexDataSql(path);
        await using ServiceProvider other = services.BuildServiceProvider();
        var indexes = new IndexCatalogs(other.GetRequiredService<IIndexUnitOfWork>(), other.GetRequiredService<IIndexCatalogReader>());
        var disk = new WorkspaceCheckoutFiles();
        var removals = new List<Guid>();
        var files = new ObservedFiles(disk, id =>
        {
            // The synchronous callback cannot finish before this independent transaction commits.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            indexes.CreateIndexAsync(workspace, $"read-{removals.Count}", "Read", "", timeout.Token).GetAwaiter().GetResult();
            try
            {
                using IDisposable competing = disk.AcquireMutation(layout, "Billing");
                throw new InvalidOperationException("Cleanup lost its checkout lock.");
            }
            catch (WorkspaceWorktreeException)
            {
                removals.Add(id);
            }
        });
        await using var runner = new CheckoutOperationRunner();
        var operations = new CheckoutOperations(store, files, runner, TimeProvider.System);
        operations.Start(workspace, "billing", CheckoutOperationKind.Clone, CloneAddress, (_, _) => Task.CompletedTask, cancellationToken);
        await runner.DisposeAsync();

        await Assert.That(removals.Count).IsEqualTo(2);
        await Assert.That(removals[0]).IsEqualTo(abandoned.Id);
        await Assert.That(removals[1]).IsNotEqualTo(abandoned.Id);
        await Assert.That(store.Read(reader => reader.Operations(workspace), cancellationToken)).IsEmpty();
        await Assert.That((await indexes.CatalogAsync(cancellationToken)).Indexes.Count).IsEqualTo(2);
    }

    private sealed class ObservedFiles(WorkspaceCheckoutFiles disk, Action<Guid> removing) : IWorkspaceCheckoutFiles
    {
        public bool RemoveStagedClone(WorkspaceLayout layout, Guid operationId)
        {
            removing(operationId);
            return disk.RemoveStagedClone(layout, operationId);
        }

        public string LayoutIdentity(WorkspaceLayout layout) => disk.LayoutIdentity(layout);
        public IDisposable AcquireMutation(WorkspaceLayout layout, string checkoutName) => disk.AcquireMutation(layout, checkoutName);
        public void RecoverWorktreeRemoval(WorkspaceLayout layout, string checkoutName) => disk.RecoverWorktreeRemoval(layout, checkoutName);
        public void RecoverQuarantine(WorkspaceLayout layout, CheckoutDeletionIntent deletion) => disk.RecoverQuarantine(layout, deletion);
        public string[] GitFolders(WorkspaceLayout layout) => disk.GitFolders(layout);
        public bool IsCheckout(string path) => disk.IsCheckout(path);
        public bool IsManagedCheckout(WorkspaceLayout layout, string path) => disk.IsManagedCheckout(layout, path);
        public bool IsManagedWorktree(WorkspaceLayout layout, string checkoutName, string path) => disk.IsManagedWorktree(layout, checkoutName, path);
        public string? WorktreeRemovalJournalPath(WorkspaceLayout layout, string checkoutName) => disk.WorktreeRemovalJournalPath(layout, checkoutName);
        public CheckoutCloneProof SealClone(WorkspaceLayout layout, Guid operationId) => disk.SealClone(layout, operationId);
        public CheckoutLinkDestination InspectLink(WorkspaceLayout layout, CheckoutLinkIntent link) => disk.InspectLink(layout, link);
        public Task<ICheckoutQuarantine?> QuarantineAsync(WorkspaceLayout layout, string checkoutName, IReadOnlyList<string> worktrees,
            Func<CheckoutDirectoryMove[], Task<bool>> retainAndRecheck, IReadOnlyDictionary<string, string>? inspected = null) =>
            disk.QuarantineAsync(layout, checkoutName, worktrees, retainAndRecheck, inspected);
    }

    private async Task<string> PrepareAsync(CancellationToken cancellationToken)
    {
        string path = Path.Combine(_directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path, cancellationToken);
        return path;
    }

    private string ExternalPath(string code) => Path.Combine(_directory.Path, code, "external");

    // Registers a workspace, with one external checkout named "pricing" on request, and stores its folder through the folder storage.
    private (Guid WorkspaceId, WorkspaceLayout Layout) Register(ServiceProvider host, string code, CancellationToken cancellation,
        bool external = false)
    {
        var workspace = new WorkspaceAggregate(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, code, code);
        var checkouts = new Dictionary<Guid, (string Path, string? ShortName)>();
        if (external)
        {
            GitRepository repository = workspace.CreateRepository("pricing");
            checkouts.Add(repository.Id, (ExternalPath(code), "Pricing service"));
        }

        if (!host.GetRequiredService<IWorkspaceRegistrationStorageService>().TryRegister(workspace, checkouts, cancellation))
        {
            throw new InvalidOperationException("The fixture workspace could not be registered.");
        }

        var layout = WorkspaceLayout.Create(Path.Combine(_directory.Path, code));
        if (host.GetRequiredService<IWorkspaceFolderStorage>().Save(workspace.Id, layout, cancellation) != WorkspaceFolderSaveOutcome.Saved)
        {
            throw new InvalidOperationException("The fixture folder could not be stored.");
        }

        return (workspace.Id, layout);
    }

    private static ServiceProvider Compose(string path, WorkspaceAccess access)
    {
        var services = new ServiceCollection();
        services.AddWorkspacePersistence(path, access);
        services.AddSingleton<IWorkspaceFolderFiles, Epic.Infra.Git.WorkspaceFolderFiles>();
        return services.BuildServiceProvider();
    }

    private static Guid Connect(ServiceProvider host, Guid workspace, CancellationToken cancellation) =>
        host.GetRequiredService<IWorkspaceProviderConnections>().Register(workspace, "GitHub", new("https://github.com"), cancellation)!.Id;

    // Links a repository the way a use case does: the workspace decides, the store saves what it decided.
    private static Guid Link(IWorkspaceCheckoutStore store, Guid workspace, GitRepository candidate, string checkoutName,
        CancellationToken cancellation) => store.Write(writer =>
        {
            WorkspaceCheckouts loaded = writer.Find(workspace)!;
            loaded.Workspace.Link(candidate, checkoutName);
            writer.AddAssignment(candidate);
            return candidate.Id;
        }, cancellation);

    private static void Release(IWorkspaceCheckoutStore store, Guid workspace, Guid repositoryId, CancellationToken cancellation) =>
        store.Write(writer =>
        {
            WorkspaceCheckouts loaded = writer.Find(workspace)!;
            GitRepository repository = loaded.Find(repositoryId)!;
            WorkspaceRepository assignment = repository.Assignment!;
            loaded.Workspace.UnassignRepository(repository);
            writer.RemoveAssignment(assignment);
            return true;
        }, cancellation);

    // Begins a change on a checkout name the way a use case does and stores it in a write of its own.
    private static Guid Begin(IWorkspaceCheckoutStore store, Guid workspace, string checkoutName, CancellationToken cancellation) =>
        store.Write(writer =>
        {
            var operation = CheckoutOperation.Begin(workspace, checkoutName, CheckoutOperationKind.Change, null, s_hostId, s_started);
            writer.Save(operation);
            return operation.Id;
        }, cancellation);

    private static GitRepository Candidate(string? cloneAddress)
    {
        var repository = new GitRepository(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, RepositoryOrigin.Local);
        if (cloneAddress is not null)
        {
            repository.LinkRemote(new Uri(cloneAddress));
        }

        return repository;
    }

    private static GitRepository HostedCandidate(Guid connection, string nativeId, string locator = Locator)
    {
        var repository = new GitRepository(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, RepositoryOrigin.GitHub, locator);
        repository.LinkHostedRemote(new Uri("https://github.com/" + locator + ".git"), Endpoint(connection), locator,
            new("github", Organization, nativeId));
        return repository;
    }

    private static ProviderConnection Endpoint(Guid connection) =>
        new(connection, WorkspaceCatalogScope.OrganizationId, RemoteProvider.GitHub, new("https://github.com"));
}
