using Epic.Database.Migrations;
using Epic.Designer;
using Epic.Designer.Contracts;
using Epic.Infra.Git;
using Epic.Modules.Designer;
using Epic.Modules.Designer.Composition;
using Epic.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.PullRequests;
using Epic.Reviews.Findings;
using Epic.Testing;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Epic.Workspace.Domain;
using Microsoft.Extensions.DependencyInjection;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.ContractTests;

/// <summary>
/// Verifies repository tracking, adoption and release through the checkout store with independent SQLite compositions and a stub hosted provider for Designer evidence.
/// </summary>
[Property("Requirement", "module-persistence-boundaries")]
public sealed class RepositoryTrackingPersistenceTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private const string Locator = "energy/pricing";
    private const string CloneAddress = "https://github.com/" + Locator + ".git";
    private const string Organization = "https://github.com/energy";
    private const string NativeId = "42";
    private const string Branch = "refs/heads/main";
    private const string Head = "2222222222222222222222222222222222222222";

    /// <summary>
    /// Removes the database after the participating adapters have released their handles.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// Competing syncs converge on the first checkout assignment without taking a second repository ID.
    /// </summary>
    [Test]
    public async Task Track_TwoHostsTrackOneClone_RegistersOneIdentity()
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider first = Compose(path, WorkspaceAccess.Unrestricted);
        await using ServiceProvider second = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, WorkspaceLayout layout) = Register(first, "one", cancellation);
        RepositoryTracking writer = Tracking(first);
        RepositoryTracking retry = Tracking(second);

        // Act
        RepositoryLinkResult[] results = await Task.WhenAll(
            Task.Run(() => writer.Track(workspace, layout, "pricing", Candidate(CloneAddress), cancellation), cancellation),
            Task.Run(() => retry.Track(workspace, layout, "pricing", Candidate(CloneAddress), cancellation), cancellation));

        // Assert
        await Assert.That(results.Count(result => result.Status == RepositoryLinkStatus.Linked)).IsEqualTo(1);
        await Assert.That(results.Count(result => result.Status == RepositoryLinkStatus.AlreadyLinked)).IsEqualTo(1);
        WorkspaceCheckouts current = Find(first, workspace, cancellation)!;
        GitRepository stored = await Assert.That(current.Repositories).HasSingleItem();
        await Assert.That(results.All(result => result.RepositoryId == stored.Id)).IsTrue();
        await Assert.That(current.Workspace.CheckoutPath(stored.Id)).IsEqualTo(layout.MainCheckoutPath("pricing"));
        await Assert.That(stored.PrimaryRemote?.HttpsCloneUrl).IsEqualTo(new Uri(CloneAddress));
        await Assert.That(stored.HostedCloneUrl).IsNull();
    }

    /// <summary>
    /// Sync can recover a released clone by URL, while a clone with no admitted origin starts a new identity.
    /// </summary>
    [Test]
    public async Task Track_CloneUrlMatchesRetainedRemote_ReusesOnlyTheAdmittedOrigin()
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, WorkspaceLayout layout) = Register(host, "one", cancellation);
        RepositoryTracking tracking = Tracking(host);
        IWorkspaceCheckoutStore store = host.GetRequiredService<IWorkspaceCheckoutStore>();
        RepositoryLinkResult first = tracking.Track(workspace, layout, "pricing", Candidate(CloneAddress), cancellation);
        WorkspaceRepository original = (await Assert.That(Find(host, workspace, cancellation)!.Repositories).HasSingleItem()).Assignment!;
        await Assert.That(TryRelease(store, workspace, layout.Folder, original, cancellation)).IsTrue();

        // Act
        RepositoryLinkResult sync = tracking.Track(workspace, layout, "pricing", Candidate(CloneAddress), cancellation);

        // Assert
        await Assert.That(sync.Status).IsEqualTo(RepositoryLinkStatus.Linked);
        await Assert.That(sync.RepositoryId).IsEqualTo(first.RepositoryId);
        await Assert.That(TryRelease(store, workspace, layout.Folder, original, cancellation)).IsTrue();

        RepositoryLinkResult unrecognized = tracking.Track(workspace, layout, "pricing", Candidate(null), cancellation);
        await Assert.That(unrecognized.Status).IsEqualTo(RepositoryLinkStatus.Linked);
        await Assert.That(unrecognized.RepositoryId).IsNotEqualTo(first.RepositoryId);
    }

    /// <summary>
    /// A sync that wins the assignment race still receives the hosted pin from the completed verified link.
    /// </summary>
    [Test]
    public async Task Track_CloneWasSyncedBeforeVerifiedAssignment_AttachesTheProviderToThatIdentity()
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider linker = Compose(path, WorkspaceAccess.Unrestricted);
        await using ServiceProvider sync = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, WorkspaceLayout layout) = Register(linker, "one", cancellation);
        Guid endpoint = linker.GetRequiredService<IWorkspaceProviderConnections>()
            .Register(workspace, "GitHub", new("https://github.com"), cancellation)!.Id;
        RepositoryTracking linkTracking = Tracking(linker);
        RepositoryTracking syncTracking = Tracking(sync);
        GitRepository candidate = HostedCandidate(endpoint, NativeId);
        await Assert.That(linkTracking.Check(workspace, layout, "pricing", candidate, cancellation)).IsEqualTo(RepositoryLinkStatus.Ready);

        // Act
        RepositoryLinkResult tracked = syncTracking.Track(workspace, layout, "pricing", Candidate(CloneAddress), cancellation);
        RepositoryLinkResult verified = linkTracking.Track(workspace, layout, "pricing", candidate, cancellation);

        // Assert
        await Assert.That(tracked.Status).IsEqualTo(RepositoryLinkStatus.Linked);
        await Assert.That(verified).IsEqualTo(new RepositoryLinkResult(RepositoryLinkStatus.AlreadyLinked, tracked.RepositoryId));
        GitRepository stored = await Assert.That(Find(sync, workspace, cancellation)!.Repositories).HasSingleItem();
        await Assert.That(stored.HostedCloneUrl).IsEqualTo(new Uri(CloneAddress));
        RepositoryRemote hosted = await Assert.That(stored.Remotes.Where(remote => remote.HostedTarget is not null)).HasSingleItem();
        await Assert.That(hosted.HostedTarget!.Identity!.NativeRepositoryId).IsEqualTo(NativeId);
    }

    /// <summary>
    /// A reused provider URL cannot attach a different native repository to the former repository's history.
    /// </summary>
    [Test]
    public async Task Track_ProviderReusesCloneUrl_KeepsDifferentIdentitiesSeparate()
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, WorkspaceLayout layout) = Register(host, "one", cancellation);
        Guid endpoint = host.GetRequiredService<IWorkspaceProviderConnections>()
            .Register(workspace, "GitHub", new("https://github.com"), cancellation)!.Id;
        RepositoryTracking tracking = Tracking(host);
        IWorkspaceCheckoutStore store = host.GetRequiredService<IWorkspaceCheckoutStore>();
        RepositoryLinkResult prior = tracking.Track(workspace, layout, "pricing", HostedCandidate(endpoint, NativeId), cancellation);
        WorkspaceRepository original = (await Assert.That(Find(host, workspace, cancellation)!.Repositories).HasSingleItem()).Assignment!;
        await Assert.That(TryRelease(store, workspace, layout.Folder, original, cancellation)).IsTrue();

        // Act
        RepositoryLinkResult replacement = tracking.Track(workspace, layout, "pricing", HostedCandidate(endpoint, "43"), cancellation);

        // Assert
        await Assert.That(replacement.Status).IsEqualTo(RepositoryLinkStatus.Linked);
        await Assert.That(replacement.RepositoryId).IsNotEqualTo(prior.RepositoryId);
    }

    /// <summary>
    /// Preflight recognizes a repository assigned outside the visible workspace without disclosing its identity or writing a reservation.
    /// </summary>
    [Test]
    public async Task Check_ActiveRemoteInAnotherWorkspace_RefusesBeforeReservingCheckout()
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, WorkspaceLayout layout) = Register(host, "one", cancellation);
        (Guid hidden, WorkspaceLayout hiddenLayout) = Register(host, "two", cancellation);
        await using ServiceProvider limited = Compose(path, WorkspaceAccess.Only(workspace));
        RepositoryTracking unrestricted = Tracking(host);
        RepositoryTracking tracking = Tracking(limited);
        GitRepository candidate = Candidate(CloneAddress);

        await Assert.That(tracking.Check(workspace, layout, "pricing", candidate, cancellation)).IsEqualTo(RepositoryLinkStatus.Ready);
        await Assert.That(Find(limited, workspace, cancellation)!.Repositories).IsEmpty();
        await Assert.That(unrestricted.Track(hidden, hiddenLayout, "pricing", Candidate(CloneAddress), cancellation).Status)
            .IsEqualTo(RepositoryLinkStatus.Linked);

        // Act and Assert
        await Assert.That(tracking.Check(hidden, hiddenLayout, "pricing", candidate, cancellation)).IsEqualTo(RepositoryLinkStatus.Changed);
        await Assert.That(tracking.Check(workspace, layout, "pricing", candidate, cancellation)).IsEqualTo(RepositoryLinkStatus.RepositoryAssigned);
        await Assert.That(tracking.Track(workspace, layout, "pricing", candidate, cancellation))
            .IsEqualTo(new RepositoryLinkResult(RepositoryLinkStatus.RepositoryAssigned));
        await Assert.That(Find(limited, workspace, cancellation)!.Repositories).IsEmpty();
    }

    /// <summary>
    /// Adoption checks checkout placement under the writer lock and never opens hidden workspace assignments.
    /// </summary>
    [Test]
    public async Task Adopt_ExternalCheckoutAndLimitedHost_ChangesOnlyThePermittedAssignment()
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, WorkspaceLayout layout) = Register(host, "one", cancellation, external: true);
        (Guid hidden, WorkspaceLayout hiddenLayout) = Register(host, "two", cancellation, external: true);
        await using ServiceProvider limited = Compose(path, WorkspaceAccess.Only(workspace));
        IWorkspaceCheckoutStore store = limited.GetRequiredService<IWorkspaceCheckoutStore>();
        RepositoryTracking tracking = Tracking(limited);
        WorkspaceRepository own = (await Assert.That(Find(limited, workspace, cancellation)!.Repositories).HasSingleItem()).Assignment!;
        WorkspaceRepository foreign = (await Assert.That(Find(host, hidden, cancellation)!.Repositories).HasSingleItem()).Assignment!;

        // Act and Assert
        await Assert.That(Find(limited, hidden, cancellation)).IsNull();
        await Assert.That(TryAdopt(store, hidden, hiddenLayout, foreign, cancellation)).IsFalse();
        await Assert.That(TryRelease(store, hidden, hiddenLayout.Folder, foreign, cancellation)).IsFalse();
        await Assert.That(tracking.Track(hidden, hiddenLayout, "new", Candidate(CloneAddress), cancellation).Status)
            .IsEqualTo(RepositoryLinkStatus.Changed);
        await Assert.That(tracking.Track(workspace, layout, "PRICING", Candidate(CloneAddress), cancellation).Status)
            .IsEqualTo(RepositoryLinkStatus.NameTaken);
        await Assert.That(TryAdopt(store, workspace, layout, own, cancellation)).IsTrue();
        await Assert.That(TryRelease(store, workspace, layout.Folder, own, cancellation)).IsFalse();

        WorkspaceCheckouts current = Find(limited, workspace, cancellation)!;
        GitRepository managed = await Assert.That(current.Repositories).HasSingleItem();
        await Assert.That(managed.Id).IsEqualTo(own.RepositoryId);
        await Assert.That(managed.Assignment!.Placement.IsManaged).IsTrue();
        await Assert.That(current.Workspace.CheckoutPath(managed.Id)).IsEqualTo(layout.MainCheckoutPath("pricing"));
        await Assert.That((await Assert.That(Find(host, hidden, cancellation)!.Repositories).HasSingleItem()).Assignment!.Placement.ExternalPath)
            .IsEqualTo(foreign.Placement.ExternalPath);
    }

    /// <summary>
    /// Releasing the checkout hides Reviews inventory until provider identity relinks it, and leaves Designer evidence readable throughout.
    /// </summary>
    [Test]
    public async Task Release_ReviewsAndDesignerShareDatabase_RelinkingRestoresTheSameReviewRows()
    {
        // Arrange
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted, withDesigner: true);
        (Guid workspace, WorkspaceLayout layout) = Register(host, "one", cancellation);
        IDesignerSources sources = host.GetRequiredService<IDesignerSources>();
        Guid connection = (await sources.RegisterProviderAsync(new(workspace, "github", new("https://github.com")), cancellation)).Id;
        GitSourceDetail source = await sources.RegisterSourceAsync(new(workspace, connection, Locator), cancellation);
        RepositoryTracking tracking = Tracking(host);
        IWorkspaceCheckoutStore store = host.GetRequiredService<IWorkspaceCheckoutStore>();
        RepositoryLinkResult linked = tracking.Track(workspace, layout, "pricing", HostedCandidate(connection, NativeId), cancellation);
        await Assert.That(linked.Status).IsEqualTo(RepositoryLinkStatus.Linked);
        Guid repository = linked.RepositoryId!.Value;
        (string findingId, string flagId) = await RecordReviewAsync(host, workspace, repository, cancellation);
        ImplementationUpdateDetail evidence = await RecordDesignerAsync(host, workspace, source.Id, cancellation);
        IReviewQueryService inventory = host.GetRequiredService<IReviewQueryService>();
        IPullRequestReviewStorageService reviews = host.GetRequiredService<IPullRequestReviewStorageService>();
        await AssertReviewAsync();
        await AssertDesignerAsync();

        // Act
        WorkspaceRepository checkout = (await Assert.That(Find(host, workspace, cancellation)!.Repositories).HasSingleItem()).Assignment!;
        await Assert.That(TryRelease(store, workspace, layout.Folder, checkout, cancellation)).IsTrue();

        // Assert
        ReviewSnapshot absent = await inventory.ReadAsync(new(workspace), cancellation);
        await Assert.That(absent.Findings.Items).IsEmpty();
        await Assert.That(absent.Flags.Items).IsEmpty();
        await Assert.That(await reviews.ListAsync(workspace, cancellation)).IsEmpty();
        await AssertDesignerAsync();

        (Guid other, WorkspaceLayout otherLayout) = Register(host, "other", cancellation);
        var cloneOnly = new GitRepository(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, RepositoryOrigin.Local);
        cloneOnly.LinkRemote(new Uri("https://github.com/" + Locator + ".git"));
        RepositoryLinkResult foreign = tracking.Track(other, otherLayout, "pricing", cloneOnly, cancellation);
        await Assert.That(foreign).IsEqualTo(new RepositoryLinkResult(RepositoryLinkStatus.HostedIdentityRequired));
        ReviewSnapshot otherInventory = await inventory.ReadAsync(new(other), cancellation);
        await Assert.That(otherInventory.Findings.Items).IsEmpty();
        await Assert.That(otherInventory.Flags.Items).IsEmpty();
        await Assert.That(await reviews.ListAsync(other, cancellation)).IsEmpty();
        string organization = WorkspaceCatalogScope.OrganizationId.ToString("D");
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            await Assert.That(() => db.InsertCheckout(repository.ToString("D"), other.ToString("D"), organization, "pricing", "PRICING", null))
                .ThrowsExactly<Microsoft.Data.Sqlite.SqliteException>();
        }

        const string renamed = "energy/renamed-pricing";
        RepositoryLinkResult relink = tracking.Track(workspace, layout, "renamed-pricing", HostedCandidate(connection, NativeId, renamed), cancellation);
        await Assert.That(relink).IsEqualTo(new RepositoryLinkResult(RepositoryLinkStatus.Linked, repository));
        GitRepository restored = await Assert.That(Find(host, workspace, cancellation)!.Repositories).HasSingleItem();
        await Assert.That(restored.OwnerWorkspaceId).IsEqualTo(workspace);
        await Assert.That(restored.HostedCloneUrl).IsEqualTo(new Uri("https://github.com/" + renamed + ".git"));
        RepositoryRemote hosted = await Assert.That(restored.Remotes.Where(remote => remote.HostedTarget is not null)).HasSingleItem();
        await Assert.That(hosted.HostedTarget!.RepositoryLocator).IsEqualTo(renamed);
        await AssertReviewAsync();
        await AssertDesignerAsync();

        async Task AssertReviewAsync()
        {
            ReviewSnapshot listed = await inventory.ReadAsync(new(workspace), cancellation);
            await Assert.That((await Assert.That(listed.Findings.Items).HasSingleItem()).Id).IsEqualTo(findingId);
            await Assert.That((await Assert.That(listed.Flags.Items).HasSingleItem()).Id).IsEqualTo(flagId);
            await Assert.That((await Assert.That(await reviews.ListAsync(workspace, cancellation)).HasSingleItem()).RepositoryId).IsEqualTo(repository);
        }

        async Task AssertDesignerAsync()
        {
            GitSourceCatalog catalog = await sources.ListSourcesAsync(workspace, cancellation);
            await Assert.That((await Assert.That(catalog.Sources).HasSingleItem())).IsEqualTo(source);
            ImplementationUpdateDetail retained = await host.GetRequiredService<IDesignerEvidence>()
                .ReadUpdateAsync(workspace, evidence.Update.Id, cancellation);
            await Assert.That(retained.Update).IsEqualTo(evidence.Update);
            await Assert.That(retained.Locations).IsEquivalentTo(evidence.Locations, CollectionOrdering.Matching);
        }
    }

    private async Task<string> PrepareAsync(CancellationToken cancellationToken)
    {
        string path = Path.Combine(_directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path, cancellationToken);
        return path;
    }

    private (Guid WorkspaceId, WorkspaceLayout Layout) Register(ServiceProvider host, string code, CancellationToken cancellation,
        bool external = false)
    {
        var workspace = new WorkspaceAggregate(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, code, code);
        var checkouts = new Dictionary<Guid, (string Path, string? ShortName)>();
        if (external)
        {
            GitRepository repository = workspace.CreateRepository("pricing");
            checkouts.Add(repository.Id, (Path.Combine(_directory.Path, code, "external"), null));
        }

        IWorkspaceRegistrationStorageService registrations = host.GetRequiredService<IWorkspaceRegistrationStorageService>();
        if (!registrations.TryRegister(workspace, checkouts, cancellation))
        {
            throw new InvalidOperationException("The fixture workspace could not be registered.");
        }

        var layout = WorkspaceLayout.Create(Path.Combine(_directory.Path, code));
        if (host.GetRequiredService<IWorkspaceFolderStorage>().Save(workspace.Id, layout, cancellation) != WorkspaceFolderSaveOutcome.Saved)
        {
            throw new InvalidOperationException("The fixture workspace folder could not be retained.");
        }

        return (workspace.Id, layout);
    }

    private static ServiceProvider Compose(string path, WorkspaceAccess access, bool withDesigner = false)
    {
        var services = new ServiceCollection();
        services.AddWorkspacePersistence(path, access);
        services.AddSingleton<IWorkspaceFolderFiles, Epic.Infra.Git.WorkspaceFolderFiles>();
        services.AddReviewsPersistence(path);
        if (withDesigner)
        {
            var git = new DesignerTests.GitReader();
            services.AddLogging();
            services.AddSingleton<IHostedGitSourceReader>(git);
            services.AddSingleton<IWorkspaceHostedRepositoryResolver>(git);
            services.AddSingleton<IWorkspaceCheckoutOriginReader, GitOriginQueryService>();
            services.AddSingleton<IWorkspaceHostedCheckoutBinding, WorkspaceHostedCheckoutBinding>();
            LocalDesignerModule.Create(path).ConfigureServices(services);
        }

        return services.BuildServiceProvider();
    }

    // The use case of the host, over the checkout store of that host.
    private static RepositoryTracking Tracking(ServiceProvider host) =>
        host.GetService<RepositoryTracking>() ?? new RepositoryTracking(host.GetRequiredService<IWorkspaceCheckoutStore>());

    private static WorkspaceCheckouts? Find(ServiceProvider host, Guid workspace, CancellationToken cancellation) =>
        host.GetRequiredService<IWorkspaceCheckoutStore>().Read(reader => reader.Find(workspace), cancellation);

    // Adopts the clone in the workspace folder the way RepositoryLinking.AdoptAsync stores it: only while the folder,
    // the checkout name and the external placement the caller observed are still what is stored.
    private static bool TryAdopt(IWorkspaceCheckoutStore store, Guid workspaceId, WorkspaceLayout layout, WorkspaceRepository observed,
        CancellationToken cancellation) => store.Write(writer =>
        {
            if (writer.Find(workspaceId) is not { } now
                || !string.Equals(now.Workspace.Folder, layout.Folder, WorkspaceLayout.NameComparison)
                || now.Workspace.FindAssignment(observed.RepositoryId) is not { } held
                || !string.Equals(held.CheckoutName, observed.CheckoutName, StringComparison.Ordinal)
                || held.Placement != observed.Placement
                || held.Placement.IsManaged
                || !WorkspaceLayout.IsDirectoryName(held.CheckoutName))
            {
                return false;
            }

            writer.SavePlacement(now.Workspace.Adopt(observed.RepositoryId));
            return true;
        }, cancellation);

    // Releases the checkout the way RepositoryDeletion stores it: only while the folder, the checkout name and the
    // placement the caller observed are still what is stored. The repository and its remotes stay.
    private static bool TryRelease(IWorkspaceCheckoutStore store, Guid workspaceId, string? expectedFolder, WorkspaceRepository observed,
        CancellationToken cancellation) => store.Write(writer =>
        {
            if (writer.Find(workspaceId) is not { } now
                || !string.Equals(now.Workspace.Folder, expectedFolder, WorkspaceLayout.NameComparison)
                || now.Find(observed.RepositoryId) is not { Assignment: { } held } repository
                || !string.Equals(held.CheckoutName, observed.CheckoutName, StringComparison.Ordinal)
                || held.Placement != observed.Placement
                || !now.Workspace.UnassignRepository(repository))
            {
                return false;
            }

            writer.RemoveAssignment(held);
            return true;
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
        Guid organization = WorkspaceCatalogScope.OrganizationId;
        var repository = new GitRepository(Guid.NewGuid(), organization, RepositoryOrigin.GitHub, "PRICING");
        var endpoint = new ProviderConnection(connection, organization, RemoteProvider.GitHub, new("https://github.com"));
        repository.LinkHostedRemote(new Uri("https://github.com/" + locator + ".git"), endpoint, locator, new("github", Organization, nativeId));
        return repository;
    }

    private static async Task<(string FindingId, string FlagId)> RecordReviewAsync(ServiceProvider host, Guid workspace, Guid repository,
        CancellationToken cancellation)
    {
        IWorkspaceCatalogQueryService catalog = host.GetRequiredService<IWorkspaceCatalogQueryService>();
        var findings = new FindingService(host.GetRequiredService<IFindingStorageService>(), catalog, TimeProvider.System);
        FindingResponse finding = await findings.RegisterAsync(new("pricing-finding", "Lost quote", "The quote can disappear.", "Reviewer",
            "pricing", "pricing-revision", 1, "High", "", repository), cancellation);
        var flags = new FlagRegistrationService(host.GetRequiredService<IFlagRegistrationStorageService>(), catalog, TimeProvider.System,
            LocalOnlyHostedCommitVerifier.Instance);
        RegisteredFlag flag = await flags.RegisterAsync(new("pricing-flag", workspace, repository, "Late price", "The price arrives late.",
            "Reviewer", ReviewTestData.Source.Commit, new EvidencePayload(new("Reporter")), SeverityLevel.Low, "Flag evidence",
            Branch: ReviewTestData.Source.Branch), cancellation);
        IPullRequestReviewStorageService reviews = host.GetRequiredService<IPullRequestReviewStorageService>();
        var pull = new PullRequest(new("github", Organization, NativeId), 7, null, null, "feature/pricing", "main",
            "Fix a quote", "open", false, "Developer", null, null, null, DateTimeOffset.UtcNow);
        await reviews.SelectForReviewAsync(workspace, repository, pull, cancellation);
        return (finding.Id, flag.Id);
    }

    private static async Task<ImplementationUpdateDetail> RecordDesignerAsync(ServiceProvider host, Guid workspace, Guid source,
        CancellationToken cancellation)
    {
        string domain = (await host.GetRequiredService<IDesignerDefinitions>().SaveDomainAsync(workspace, null,
            new("Pricing", "Price new quotes.", null, null, null, "Draft"), cancellation)).Id;
        var step = Guid.NewGuid();
        ProcessFlowResult flow = await host.GetRequiredService<IDesignerProcesses>().SaveFlowAsync(new(workspace, domain, Guid.NewGuid(), "Quote orders", null, null,
            Steps: [new(step, "Price", "Price the quote.", 0)]), cancellation);
        StepRequirementLinkReceipt requirement = await host.GetRequiredService<IDesignerRequirements>()
            .LinkRequirementAsync(new(workspace, step, "quote-price", "Retain the price."), cancellation);
        var location = new CodeLocationInput("src/Pricing.cs", 1, 2, "Saves the quote.");
        return await host.GetRequiredService<IDesignerEvidence>().RecordUpdateAsync(new(workspace, step, requirement.Requirement.Id, source,
            Branch, Head, requirement.Requirement.DescriptionVersion, flow.Steps.Single().DescriptionVersion, null, Guid.NewGuid(),
            ImplementationAssessment.Implemented, "Stores a quote.", null, [location]), "Reviewer", cancellation);
    }
}
