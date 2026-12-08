using Epic.Database.Migrations;
using Epic.Designer;
using Epic.Designer.Contracts;
using Epic.Infra.Git;
using Epic.Modules.Designer;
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
/// Verifies checkout assignment, retention and scope with independent SQLite compositions and a stub hosted provider for Designer evidence.
/// </summary>
[Property("Requirement", "module-persistence-boundaries")]
public sealed class RepositoryLinkStorageTests : IDisposable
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
    public async Task Link_TwoHostsTrackOneClone_RegistersOneIdentity()
    {
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider first = Compose(path, WorkspaceAccess.Unrestricted);
        await using ServiceProvider second = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, WorkspaceLayout layout) = Register(first, "one", cancellation);
        IRepositoryLinkStorage writer = first.GetRequiredService<IRepositoryLinkStorage>();
        IRepositoryLinkStorage retry = second.GetRequiredService<IRepositoryLinkStorage>();

        RepositoryLinkResult[] results = await Task.WhenAll(
            Task.Run(() => writer.TryLink(workspace, layout, "pricing", Candidate(CloneAddress), cancellation), cancellation),
            Task.Run(() => retry.TryLink(workspace, layout, "pricing", Candidate(CloneAddress), cancellation), cancellation));

        await Assert.That(results.Count(result => result.Status == RepositoryLinkStatus.Linked)).IsEqualTo(1);
        await Assert.That(results.Count(result => result.Status == RepositoryLinkStatus.AlreadyLinked)).IsEqualTo(1);
        ManagedRepositoryCheckout stored = await Assert.That(writer.Read(workspace, cancellation)!.Checkouts).HasSingleItem();
        await Assert.That(results.All(result => result.RepositoryId == stored.RepositoryId)).IsTrue();
        await Assert.That(stored.CheckoutPath).IsEqualTo(layout.MainCheckoutPath("pricing"));
        await Assert.That(stored.KnownCloneUrl).IsEqualTo(new Uri(CloneAddress));
        await Assert.That(stored.CloneUrl).IsNull();
    }

    /// <summary>
    /// Sync can recover a released clone by URL, while a clone with no admitted origin starts a new identity.
    /// </summary>
    [Test]
    public async Task Link_CloneUrlMatchesRetainedRemote_ReusesOnlyTheAdmittedOrigin()
    {
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, WorkspaceLayout layout) = Register(host, "one", cancellation);
        IRepositoryLinkStorage storage = host.GetRequiredService<IRepositoryLinkStorage>();
        RepositoryLinkResult first = storage.TryLink(workspace, layout, "pricing", Candidate(CloneAddress), cancellation);
        ManagedRepositoryCheckout original = await Assert.That(storage.Read(workspace, cancellation)!.Checkouts).HasSingleItem();
        await Assert.That(storage.TryRelease(workspace, layout.Folder, original, cancellation)).IsTrue();

        RepositoryLinkResult sync = storage.TryLink(workspace, layout, "pricing", Candidate(CloneAddress), cancellation);
        await Assert.That(sync.Status).IsEqualTo(RepositoryLinkStatus.Linked);
        await Assert.That(sync.RepositoryId).IsEqualTo(first.RepositoryId);
        await Assert.That(storage.TryRelease(workspace, layout.Folder, original, cancellation)).IsTrue();

        RepositoryLinkResult unrecognized = storage.TryLink(workspace, layout, "pricing", Candidate(null), cancellation);
        await Assert.That(unrecognized.Status).IsEqualTo(RepositoryLinkStatus.Linked);
        await Assert.That(unrecognized.RepositoryId).IsNotEqualTo(first.RepositoryId);
    }

    /// <summary>
    /// A sync that wins the assignment race still receives the hosted pin from the completed verified link.
    /// </summary>
    [Test]
    public async Task Link_CloneWasSyncedBeforeVerifiedAssignment_AttachesTheProviderToThatIdentity()
    {
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider linker = Compose(path, WorkspaceAccess.Unrestricted);
        await using ServiceProvider sync = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, WorkspaceLayout layout) = Register(linker, "one", cancellation);
        Guid endpoint = linker.GetRequiredService<IWorkspaceProviderConnections>()
            .Register(workspace, "GitHub", new("https://github.com"), cancellation)!.Id;
        IRepositoryLinkStorage linkStorage = linker.GetRequiredService<IRepositoryLinkStorage>();
        IRepositoryLinkStorage syncStorage = sync.GetRequiredService<IRepositoryLinkStorage>();
        GitRepository candidate = HostedCandidate(endpoint, NativeId);
        await Assert.That(linkStorage.CheckLink(workspace, layout, "pricing", candidate, cancellation)).IsEqualTo(RepositoryLinkStatus.Ready);

        RepositoryLinkResult tracked = syncStorage.TryLink(workspace, layout, "pricing", Candidate(CloneAddress), cancellation);
        RepositoryLinkResult verified = linkStorage.TryLink(workspace, layout, "pricing", candidate, cancellation);

        await Assert.That(tracked.Status).IsEqualTo(RepositoryLinkStatus.Linked);
        await Assert.That(verified).IsEqualTo(new RepositoryLinkResult(RepositoryLinkStatus.AlreadyLinked, tracked.RepositoryId));
        ManagedRepositoryCheckout stored = await Assert.That(syncStorage.Read(workspace, cancellation)!.Checkouts).HasSingleItem();
        await Assert.That(stored.CloneUrl).IsEqualTo(new Uri(CloneAddress));
        await Assert.That((await Assert.That(stored.HostedRepositories).HasSingleItem()).Identity!.NativeRepositoryId).IsEqualTo(NativeId);
    }

    /// <summary>
    /// A reused provider URL cannot attach a different native repository to the former repository's history.
    /// </summary>
    [Test]
    public async Task Link_ProviderReusesCloneUrl_KeepsDifferentIdentitiesSeparate()
    {
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, WorkspaceLayout layout) = Register(host, "one", cancellation);
        Guid endpoint = host.GetRequiredService<IWorkspaceProviderConnections>()
            .Register(workspace, "GitHub", new("https://github.com"), cancellation)!.Id;
        IRepositoryLinkStorage storage = host.GetRequiredService<IRepositoryLinkStorage>();
        RepositoryLinkResult prior = storage.TryLink(workspace, layout, "pricing", HostedCandidate(endpoint, NativeId), cancellation);
        ManagedRepositoryCheckout original = await Assert.That(storage.Read(workspace, cancellation)!.Checkouts).HasSingleItem();
        await Assert.That(storage.TryRelease(workspace, layout.Folder, original, cancellation)).IsTrue();

        RepositoryLinkResult replacement = storage.TryLink(workspace, layout, "pricing", HostedCandidate(endpoint, "43"), cancellation);

        await Assert.That(replacement.Status).IsEqualTo(RepositoryLinkStatus.Linked);
        await Assert.That(replacement.RepositoryId).IsNotEqualTo(prior.RepositoryId);
    }

    /// <summary>
    /// Preflight recognizes a repository assigned outside the visible workspace without disclosing its identity or writing a reservation.
    /// </summary>
    [Test]
    public async Task CheckLink_ActiveRemoteInAnotherWorkspace_RefusesBeforeReservingCheckout()
    {
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, WorkspaceLayout layout) = Register(host, "one", cancellation);
        (Guid hidden, WorkspaceLayout hiddenLayout) = Register(host, "two", cancellation);
        await using ServiceProvider limited = Compose(path, WorkspaceAccess.Only(workspace));
        IRepositoryLinkStorage unrestricted = host.GetRequiredService<IRepositoryLinkStorage>();
        IRepositoryLinkStorage storage = limited.GetRequiredService<IRepositoryLinkStorage>();
        GitRepository candidate = Candidate(CloneAddress);

        await Assert.That(storage.CheckLink(workspace, layout, "pricing", candidate, cancellation)).IsEqualTo(RepositoryLinkStatus.Ready);
        await Assert.That(storage.Read(workspace, cancellation)!.Checkouts).IsEmpty();
        await Assert.That(unrestricted.TryLink(hidden, hiddenLayout, "pricing", Candidate(CloneAddress), cancellation).Status)
            .IsEqualTo(RepositoryLinkStatus.Linked);

        await Assert.That(storage.CheckLink(hidden, hiddenLayout, "pricing", candidate, cancellation)).IsEqualTo(RepositoryLinkStatus.Changed);
        await Assert.That(storage.CheckLink(workspace, layout, "pricing", candidate, cancellation)).IsEqualTo(RepositoryLinkStatus.RepositoryAssigned);
        await Assert.That(storage.TryLink(workspace, layout, "pricing", candidate, cancellation))
            .IsEqualTo(new RepositoryLinkResult(RepositoryLinkStatus.RepositoryAssigned));
        await Assert.That(storage.Read(workspace, cancellation)!.Checkouts).IsEmpty();
    }

    /// <summary>
    /// Adoption checks checkout placement under the writer lock and never opens hidden workspace assignments.
    /// </summary>
    [Test]
    public async Task Adopt_ExternalCheckoutAndLimitedHost_ChangesOnlyThePermittedAssignment()
    {
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted);
        (Guid workspace, WorkspaceLayout layout) = Register(host, "one", cancellation, external: true);
        (Guid hidden, WorkspaceLayout hiddenLayout) = Register(host, "two", cancellation, external: true);
        await using ServiceProvider limited = Compose(path, WorkspaceAccess.Only(workspace));
        IRepositoryLinkStorage storage = limited.GetRequiredService<IRepositoryLinkStorage>();
        IRepositoryLinkStorage unrestricted = host.GetRequiredService<IRepositoryLinkStorage>();
        ManagedRepositoryCheckout own = await Assert.That(storage.Read(workspace, cancellation)!.Checkouts).HasSingleItem();
        ManagedRepositoryCheckout foreign = await Assert.That(unrestricted.Read(hidden, cancellation)!.Checkouts).HasSingleItem();

        await Assert.That(storage.Read(hidden, cancellation)).IsNull();
        await Assert.That(storage.TryAdopt(hidden, hiddenLayout, foreign, cancellation)).IsFalse();
        await Assert.That(storage.TryRelease(hidden, hiddenLayout.Folder, foreign, cancellation)).IsFalse();
        await Assert.That(storage.TryLink(hidden, hiddenLayout, "new", Candidate(CloneAddress), cancellation).Status)
            .IsEqualTo(RepositoryLinkStatus.Changed);
        await Assert.That(storage.TryLink(workspace, layout, "PRICING", Candidate(CloneAddress), cancellation).Status)
            .IsEqualTo(RepositoryLinkStatus.NameTaken);
        await Assert.That(storage.TryAdopt(workspace, layout, own, cancellation)).IsTrue();
        await Assert.That(storage.TryRelease(workspace, layout.Folder, own, cancellation)).IsFalse();

        ManagedRepositoryCheckout managed = await Assert.That(storage.Read(workspace, cancellation)!.Checkouts).HasSingleItem();
        await Assert.That(managed.RepositoryId).IsEqualTo(own.RepositoryId);
        await Assert.That(managed.StoredPath).IsNull();
        await Assert.That(managed.CheckoutPath).IsEqualTo(layout.MainCheckoutPath("pricing"));
        await Assert.That((await Assert.That(unrestricted.Read(hidden, cancellation)!.Checkouts).HasSingleItem()).StoredPath)
            .IsEqualTo(foreign.StoredPath);
    }

    /// <summary>
    /// Releasing the checkout hides Reviews inventory until provider identity relinks it, and leaves Designer evidence readable throughout.
    /// </summary>
    [Test]
    public async Task Release_ReviewsAndDesignerShareDatabase_RelinkingRestoresTheSameReviewRows()
    {
        CancellationToken cancellation = TestContext.Current!.Execution.CancellationToken;
        string path = await PrepareAsync(cancellation);
        await using ServiceProvider host = Compose(path, WorkspaceAccess.Unrestricted, withDesigner: true);
        (Guid workspace, WorkspaceLayout layout) = Register(host, "one", cancellation);
        IDesignerSources sources = host.GetRequiredService<IDesignerSources>();
        Guid connection = sources.RegisterProvider(new(workspace, "github", new("https://github.com")), cancellation).Id;
        GitSourceDetail source = await sources.RegisterSourceAsync(new(workspace, connection, Locator), cancellation);
        IRepositoryLinkStorage assignments = host.GetRequiredService<IRepositoryLinkStorage>();
        RepositoryLinkResult linked = assignments.TryLink(workspace, layout, "pricing", HostedCandidate(connection, NativeId), cancellation);
        await Assert.That(linked.Status).IsEqualTo(RepositoryLinkStatus.Linked);
        Guid repository = linked.RepositoryId!.Value;
        (string findingId, string flagId) = await RecordReviewAsync(host, workspace, repository, cancellation);
        ImplementationUpdateDetail evidence = await RecordDesignerAsync(host, workspace, source.Id, cancellation);
        IReviewQueryService inventory = host.GetRequiredService<IReviewQueryService>();
        IPullRequestReviewStorageService reviews = host.GetRequiredService<IPullRequestReviewStorageService>();
        await AssertReviewAsync();
        await AssertDesignerAsync();

        ManagedRepositoryCheckout checkout = await Assert.That(assignments.Read(workspace, cancellation)!.Checkouts).HasSingleItem();
        await Assert.That(assignments.TryRelease(workspace, layout.Folder, checkout, cancellation)).IsTrue();

        ReviewSnapshot absent = await inventory.ReadAsync(new(workspace), cancellation);
        await Assert.That(absent.Findings.Items).IsEmpty();
        await Assert.That(absent.Flags.Items).IsEmpty();
        await Assert.That(await reviews.ListAsync(workspace, cancellation)).IsEmpty();
        await AssertDesignerAsync();

        const string renamed = "energy/renamed-pricing";
        RepositoryLinkResult relink = assignments.TryLink(workspace, layout, "renamed-pricing", HostedCandidate(connection, NativeId, renamed), cancellation);
        await Assert.That(relink).IsEqualTo(new RepositoryLinkResult(RepositoryLinkStatus.Linked, repository));
        ManagedRepositoryCheckout restored = await Assert.That(assignments.Read(workspace, cancellation)!.Checkouts).HasSingleItem();
        await Assert.That(restored.CloneUrl).IsEqualTo(new Uri("https://github.com/" + renamed + ".git"));
        await Assert.That((await Assert.That(restored.HostedRepositories).HasSingleItem()).RepositoryLocator).IsEqualTo(renamed);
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
        if (!host.GetRequiredService<IWorkspaceFolderStorage>().Save(workspace.Id, layout, cancellation))
        {
            throw new InvalidOperationException("The fixture workspace folder could not be retained.");
        }

        return (workspace.Id, layout);
    }

    private static ServiceProvider Compose(string path, WorkspaceAccess access, bool withDesigner = false)
    {
        var services = new ServiceCollection();
        services.AddWorkspacePersistence(path, access);
        services.AddReviewsPersistence(path);
        if (withDesigner)
        {
            var git = new DesignerTests.GitReader();
            services.AddLogging();
            services.AddSingleton<IHostedGitSourceReader>(git);
            services.AddSingleton<IWorkspaceHostedRepositoryResolver>(git);
            services.AddSingleton<IWorkspaceCheckoutOriginReader, GitOriginQueryService>();
            services.AddSingleton<IWorkspaceHostedCheckoutBinding, WorkspaceHostedCheckoutBinding>();
            DesignerModule.ConfigureServices(services, path);
        }

        return services.BuildServiceProvider();
    }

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
        string domain = host.GetRequiredService<IDesignerDefinitions>().SaveDomain(workspace, null,
            new("Pricing", "Price new quotes.", null, null, null, "Draft"), cancellation).Id;
        var step = Guid.NewGuid();
        ProcessFlowResult flow = host.GetRequiredService<IDesignerProcesses>().SaveFlow(new(workspace, domain, Guid.NewGuid(), "Quote orders", null, null,
            Steps: [new(step, "Price", "Price the quote.", 0)]), cancellation);
        StepRequirementLinkReceipt requirement = host.GetRequiredService<IDesignerRequirements>()
            .LinkRequirement(new(workspace, step, "quote-price", "Retain the price."), cancellation);
        var location = new CodeLocationInput("src/Pricing.cs", 1, 2, "Saves the quote.");
        return await host.GetRequiredService<IDesignerEvidence>().RecordUpdateAsync(new(workspace, step, requirement.Requirement.Id, source,
            Branch, Head, requirement.Requirement.DescriptionVersion, flow.Steps.Single().DescriptionVersion, null, Guid.NewGuid(),
            ImplementationAssessment.Implemented, "Stores a quote.", null, [location]), "Reviewer", cancellation);
    }
}
