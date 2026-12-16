using System.Text;
using Epic.Database.Migrations;
using Epic.Designer;
using Epic.Designer.Contracts;
using Epic.Index;
using Epic.Index.Data.Sql;
using Epic.Infra.Git;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Modules.Designer;
using Epic.Modules.Designer.Composition;
using Epic.Modules.Reviews;
using Epic.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.Issues;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Domain;
using Epic.Reviews.Findings;
using Epic.Testing;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;
using WorkspaceLayout = Epic.Workspace.Domain.WorkspaceLayout;

namespace Epic.ContractTests;

/// <summary>
/// Verifies that a host limited to selected workspaces cannot reach the others through any SQL adapter.
/// </summary>
/// <remarks>
/// Each test arranges one permitted and one hidden workspace through an unlimited composition, then
/// reads through a composition limited to the permitted workspace. Both use the production registrations.
/// </remarks>
[Property("Requirement", "workspace-access")]
public sealed class WorkspaceAccessTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private Func<WorkspaceAccess, ServiceProvider> Sut => access => Compose(Path.Combine(_directory.Path, "epic.db"), access);

    private static readonly Guid s_organization = WorkspaceCatalogScope.OrganizationId;

    public void Dispose() => _directory.Dispose();

    [Test]
    public async Task Catalog_LimitedHost_HidesOtherWorkspacesAndTheirRepositories()
    {
        // Arrange
        Arrangement arranged = await ArrangeAsync(_directory);

        // Act
        IWorkspaceCatalogQueryService subject = new SqliteWorkspaceCatalogQueryService(arranged.Path, WorkspaceAccess.Only(arranged.Permitted));

        // Assert
        await Assert.That(subject.Access.IsRestricted).IsTrue();
        await Assert.That(subject.ListWorkspaces().Select(row => row.Id)).IsEquivalentTo(new[] { arranged.Permitted }, CollectionOrdering.Matching);
        await Assert.That(subject.ListWorkspaces(s_organization).Select(row => row.Id)).IsEquivalentTo(new[] { arranged.Permitted }, CollectionOrdering.Matching);
        await Assert.That(subject.FindWorkspace(arranged.Hidden)).IsNull();
        await Assert.That(subject.ListRepositories(arranged.Hidden)).IsEmpty();
        await Assert.That(subject.FindRepository(arranged.HiddenRepository)).IsNull();
        await Assert.That((subject.ListRepositories(arranged.Permitted).Single()).RepositoryId).IsEqualTo(arranged.PermittedRepository);
        await Assert.That(subject.FindRepository(arranged.PermittedRepository)).IsNotNull();
    }

    [Test]
    public async Task Catalog_EmptyLimit_HidesEveryWorkspace()
    {
        // Arrange
        Arrangement arranged = await ArrangeAsync(_directory);
        IWorkspaceCatalogQueryService subject = new SqliteWorkspaceCatalogQueryService(arranged.Path, WorkspaceAccess.Only());

        // Act
        IReadOnlyList<WorkspaceSummary> actual = subject.ListWorkspaces();

        // Assert
        await Assert.That(actual).IsEmpty();
        await Assert.That(subject.FindWorkspace(arranged.Permitted)).IsNull();
        await Assert.That(subject.ListRepositories(arranged.Permitted)).IsEmpty();
        await Assert.That(subject.FindRepository(arranged.PermittedRepository)).IsNull();
    }

    [Test]
    public async Task Catalog_UnlimitedHost_KeepsEveryWorkspaceVisible()
    {
        // Arrange
        Arrangement arranged = await ArrangeAsync(_directory);

        // Act
        IWorkspaceCatalogQueryService subject = new SqliteWorkspaceCatalogQueryService(arranged.Path);

        // Assert
        await Assert.That(subject.Access.IsRestricted).IsFalse();
        await Assert.That(subject.ListWorkspaces().Count).IsEqualTo(2);
        await Assert.That(subject.FindWorkspace(arranged.Hidden)).IsNotNull();
        await Assert.That(subject.FindRepository(arranged.HiddenRepository)).IsNotNull();
    }

    [Test]
    public async Task Registration_LimitedHost_ListsResolvesAndRegistersOnlyPermittedWorkspaces()
    {
        // Arrange
        Arrangement arranged = await ArrangeAsync(_directory);
        await using ServiceProvider open = Sut(WorkspaceAccess.Unrestricted);
        await using ServiceProvider limited = Sut(WorkspaceAccess.Only(arranged.Permitted));
        IWorkspaceRegistrationStorageService subject = limited.GetRequiredService<IWorkspaceRegistrationStorageService>();

        // Act
        IEnumerable<Guid> actual = subject.List(s_organization).Select(workspace => workspace.Id);

        // Assert
        await Assert.That(actual).IsEquivalentTo(new[] { arranged.Permitted }, CollectionOrdering.Matching);
        IWorkspaceCheckoutLookup checkouts = limited.GetRequiredService<IWorkspaceCheckoutLookup>();
        await Assert.That(checkouts.CheckoutPath(s_organization, arranged.Permitted, arranged.PermittedRepository)).IsEqualTo("C:/checkouts/permitted");
        await Assert.That(checkouts.CheckoutPath(s_organization, arranged.Hidden, arranged.HiddenRepository)).IsNull();
        await Assert.That(open.GetRequiredService<IWorkspaceCheckoutLookup>()
            .CheckoutPath(s_organization, arranged.Hidden, arranged.HiddenRepository)).IsEqualTo("C:/checkouts/hidden");
        await Assert.That(() => subject.TryRegister(
            new WorkspaceAggregate(Guid.NewGuid(), s_organization, "another", "Another"), new Dictionary<Guid, (string, string?)>(), default)).ThrowsExactly<WorkspaceSetupException>();
        await Assert.That(open.GetRequiredService<IWorkspaceRegistrationStorageService>().List(s_organization).Length).IsEqualTo(2);
    }

    [Test]
    public async Task Registration_EmptyAllowlist_OffersNoSetupDraft()
    {
        await ArrangeAsync(_directory);
        await using ServiceProvider limited = Sut(WorkspaceAccess.Only());
        var registration = new WorkspaceRegistration(limited.GetRequiredService<IWorkspaceRegistrationStorageService>(), new Epic.Infra.Git.RepositoryFolderBrowser());

        WorkspaceEntry entry = registration.Entry();
        await Assert.That(entry.Mode).IsEqualTo("workspace");
        await Assert.That(entry.DraftId).IsNull();
        await Assert.That(entry.Workspaces).IsEmpty();
        await Assert.That(() => registration.Entry(create: true)).ThrowsExactly<WorkspaceSetupException>();
    }

    /// <summary>
    /// Verifies a restricted host preserves hidden context bindings while linking available workspaces.
    /// </summary>
    [Test]
    public async Task ContextLinks_LimitedHost_ProtectsHiddenBindingsAndAllowsVisibleLinks()
    {
        // Arrange
        Arrangement arranged = await ArrangeAsync(_directory);
        await using ServiceProvider open = Sut(WorkspaceAccess.Unrestricted);
        await using ServiceProvider limited = Sut(WorkspaceAccess.Only(arranged.Permitted));
        var context = new WorkspaceContextInput("host/account", "thread");
        open.GetRequiredService<WorkspaceContextLinks>().Link(arranged.Hidden, context, "thread", default);
        WorkspaceContextLinks subject = limited.GetRequiredService<WorkspaceContextLinks>();

        // Act
        Guid? actual = subject.Resolve(context, default).WorkspaceId;

        // Assert
        await Assert.That(actual).IsNull();
        await Assert.That(() => subject.Link(arranged.Hidden, new("host/account", "other-thread"), "thread", default)).ThrowsExactly<WorkspaceSetupException>();
        await Assert.That(open.GetRequiredService<WorkspaceContextLinks>().Resolve(context, default).WorkspaceId).IsEqualTo(arranged.Hidden);
        await Assert.That(() => subject.Link(arranged.Permitted, context, "thread", default)).ThrowsExactly<WorkspaceSetupException>();
        await Assert.That(() => subject.Unlink(context, "thread", default)).ThrowsExactly<WorkspaceSetupException>();
        await Assert.That(open.GetRequiredService<WorkspaceContextLinks>().Resolve(context, default).WorkspaceId).IsEqualTo(arranged.Hidden);
        await Assert.That(subject.Link(arranged.Permitted, new("host/account", "visible-thread"), "thread", default).WorkspaceId).IsEqualTo(arranged.Permitted);
    }

    [Test]
    public async Task Findings_LimitedHost_ReadsAndRegistersOnlyInPermittedWorkspaces()
    {
        // Arrange
        Arrangement arranged = await ArrangeAsync(_directory);
        await using ServiceProvider open = Sut(WorkspaceAccess.Unrestricted);
        await using ServiceProvider limited = Sut(WorkspaceAccess.Only(arranged.Permitted));
        var all = new FindingService(open.GetRequiredService<IFindingStorageService>(), open.GetRequiredService<IWorkspaceCatalogQueryService>(), TimeProvider.System);
        FindingResponse permitted = await all.RegisterAsync(Request("permitted", arranged.PermittedRepository), CancellationToken.None);
        FindingResponse hidden = await all.RegisterAsync(Request("hidden", arranged.HiddenRepository), CancellationToken.None);
        var subject = new FindingService(limited.GetRequiredService<IFindingStorageService>(), limited.GetRequiredService<IWorkspaceCatalogQueryService>(), TimeProvider.System);

        // Act
        IEnumerable<string> actual = (await subject.QueryAsync(null, CancellationToken.None)).Select(finding => finding.Id);

        // Assert
        await Assert.That(actual).IsEquivalentTo(new[] { permitted.Id }, CollectionOrdering.Matching);
        await Assert.That(await subject.QueryAsync("hidden", CancellationToken.None)).IsEmpty();
        await Assert.That((await subject.GetAsync(permitted.Id, CancellationToken.None))!.Id).IsEqualTo(permitted.Id);
        await Assert.That((await subject.GetAsync("FND-0001", CancellationToken.None))!.Id).IsEqualTo(permitted.Id);
        await Assert.That(() => subject.GetAsync(hidden.Id, CancellationToken.None).AsTask()).ThrowsExactly<ReviewNotFoundException>();
        await Assert.That(() => subject.GetAsync("FND-0002", CancellationToken.None).AsTask()).ThrowsExactly<ReviewNotFoundException>();
        await Assert.That((await all.GetAsync("FND-0002", CancellationToken.None))!.Id).IsEqualTo(hidden.Id);
        await Assert.That((await all.QueryAsync(null, CancellationToken.None)).Count).IsEqualTo(2);
    }

    [Test]
    [Arguments("hidden")]
    [Arguments("replay")]
    [Arguments("unregistered")]
    public async Task Findings_LimitedHost_RejectsRegistrationOutsidePermittedWorkspaces(string target)
    {
        // Arrange
        Arrangement arranged = await ArrangeAsync(_directory);
        await using ServiceProvider open = Sut(WorkspaceAccess.Unrestricted);
        await using ServiceProvider limited = Sut(WorkspaceAccess.Only(arranged.Permitted));
        var all = new FindingService(open.GetRequiredService<IFindingStorageService>(), open.GetRequiredService<IWorkspaceCatalogQueryService>(), TimeProvider.System);
        RegisterFindingRequest retained = Request("retained", arranged.HiddenRepository);
        await all.RegisterAsync(retained, CancellationToken.None);
        RegisterFindingRequest request = target switch
        {
            "hidden" => Request("new", arranged.HiddenRepository),
            "replay" => retained,
            _ => Request("new", Guid.NewGuid())
        };
        var subject = new FindingService(limited.GetRequiredService<IFindingStorageService>(), limited.GetRequiredService<IWorkspaceCatalogQueryService>(), TimeProvider.System);

        // Act
        Func<Task> act = () => subject.RegisterAsync(request, CancellationToken.None).AsTask();

        // Assert
        await Assert.That(act).ThrowsExactly<ReviewValidationException>();

        await Assert.That(await all.QueryAsync(null, CancellationToken.None)).HasSingleItem();
        await Assert.That((await subject.RegisterAsync(Request("permitted", arranged.PermittedRepository), CancellationToken.None)).OperationKey).IsEqualTo("permitted");
    }

    // SECURITY.md names this exception: operation keys are unique across the database, so the caller learns that one is in use.
    [Test]
    public async Task Findings_LimitedHost_OperationKeyRetainedInAHiddenWorkspace_IsRefusedAsConflict()
    {
        // Arrange
        Arrangement arranged = await ArrangeAsync(_directory);
        await using ServiceProvider open = Sut(WorkspaceAccess.Unrestricted);
        await using ServiceProvider limited = Sut(WorkspaceAccess.Only(arranged.Permitted));
        var all = new FindingService(open.GetRequiredService<IFindingStorageService>(), open.GetRequiredService<IWorkspaceCatalogQueryService>(), TimeProvider.System);
        FindingResponse hidden = await all.RegisterAsync(Request("taken", arranged.HiddenRepository), CancellationToken.None);
        var subject = new FindingService(limited.GetRequiredService<IFindingStorageService>(), limited.GetRequiredService<IWorkspaceCatalogQueryService>(), TimeProvider.System);

        // Act
        Func<Task> act = () => subject.RegisterAsync(Request("taken", arranged.PermittedRepository), CancellationToken.None).AsTask();

        // Assert
        await Assert.That(act).ThrowsExactly<ReviewConflictException>();

        await Assert.That(await subject.QueryAsync(null, CancellationToken.None)).IsEmpty();
        await Assert.That(((await all.QueryAsync(null, CancellationToken.None)).Single()).Id).IsEqualTo(hidden.Id);
        await Assert.That((await subject.RegisterAsync(Request("free", arranged.PermittedRepository), CancellationToken.None)).OperationKey).IsEqualTo("free");
    }

    [Test]
    public async Task Flags_LimitedHost_ReadsOnlyInPermittedWorkspaces()
    {
        // Arrange
        Arrangement arranged = await ArrangeAsync(_directory);
        await using ServiceProvider open = Sut(WorkspaceAccess.Unrestricted);
        await using ServiceProvider limited = Sut(WorkspaceAccess.Only(arranged.Permitted));
        await Flags(open).RegisterAsync(FlagRequest("permitted", arranged.Permitted, arranged.PermittedRepository), CancellationToken.None);
        await Flags(open).RegisterAsync(FlagRequest("hidden", arranged.Hidden, arranged.HiddenRepository), CancellationToken.None);
        IReviewQueryService subject = limited.GetRequiredService<IReviewQueryService>();

        // Act
        var actual = ((await subject.ReadAsync(new ReviewQuery(arranged.Permitted), CancellationToken.None)).Flags.Items.Single()).Id;

        // Assert
        await Assert.That(actual).IsEqualTo("permitted");
        await Assert.That((await subject.ReadAsync(new ReviewQuery(arranged.Hidden), CancellationToken.None)).Flags.Items).IsEmpty();
        await Assert.That(await subject.FindFlagAsync(arranged.Permitted, "permitted", CancellationToken.None)).IsNotNull();
        await Assert.That(await subject.FindFlagAsync(arranged.Permitted, "hidden", CancellationToken.None)).IsNull();
        await Assert.That(await subject.FindFlagAsync(arranged.Hidden, "hidden", CancellationToken.None)).IsNull();
        await Assert.That(await open.GetRequiredService<IReviewQueryService>().FindFlagAsync(arranged.Hidden, "hidden", CancellationToken.None)).IsNotNull();
    }

    /// <summary>
    /// Keeps retained reviews and hosted issue metadata usable through the admitted assignment only.
    /// </summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Reviews_LimitedHost_AppliesTheSamePolicyWithEitherAssignmentReader(bool custom)
    {
        Arrangement arranged = await ArrangeAsync(_directory);
        await using ServiceProvider open = Sut(WorkspaceAccess.Unrestricted);
        Guid repository = custom ? arranged.HiddenRepository : arranged.PermittedRepository;
        Guid originalWorkspace = custom ? arranged.Hidden : arranged.Permitted;
        var provider = new FollowUpProvider();
        IWorkspaceRepositoryIdentityStore openIdentities = open.GetRequiredService<IWorkspaceRepositoryIdentityStore>();
        var findings = new FindingService(open.GetRequiredService<IFindingStorageService>(),
            open.GetRequiredService<IWorkspaceCatalogQueryService>(), TimeProvider.System);
        FindingResponse retained = await findings.RegisterAsync(Request("follow-up", repository), CancellationToken.None);
        await Flags(open).RegisterAsync(FlagRequest("assigned", originalWorkspace, repository), CancellationToken.None);

        RepositoryCheckout checkout = open.GetRequiredService<IWorkspaceCatalogQueryService>().ListRepositories(originalWorkspace).Single();
        IWorkspaceRepositoryAssignments? customReader = custom ? new FixedAssignments(checkout) : null;
        await using ServiceProvider limited = Compose(arranged.Path, WorkspaceAccess.Only(arranged.Permitted), customReader);
        IWorkspaceRepositoryAssignments assignments = limited.GetRequiredService<IWorkspaceRepositoryAssignments>();
        IWorkspaceCatalogQueryService catalog = limited.GetRequiredService<IWorkspaceCatalogQueryService>();
        var issues = new FindingIssueService(limited.GetRequiredService<IFindingPublicationTargetReader>(),
            limited.GetRequiredService<IFindingIssuePublicationStorage>(), catalog, assignments, provider, provider, TimeProvider.System,
            limited.GetRequiredService<IWorkspaceRepositoryIdentityStore>());
        IReviewQueryService query = limited.GetRequiredService<IReviewQueryService>();
        if (custom)
        {
            await Assert.That(catalog.FindRepository(repository)).IsNull();
            ReviewValidationException unpinned = (await Assert.That(() => issues.GetTargetAsync(arranged.Permitted, retained.Id, CancellationToken.None))
                .ThrowsExactly<ReviewValidationException>())!;
            await Assert.That(unpinned.Message).Contains("registered workspace", StringComparison.Ordinal);
            await Assert.That(provider.Resolutions).IsEqualTo(0);
            await Assert.That(openIdentities.TryPin(originalWorkspace, repository, provider.Identity, provider.Url, CancellationToken.None)).IsTrue();
        }

        await Assert.That((await query.ReadAsync(new ReviewQuery(arranged.Permitted), CancellationToken.None)).Flags.Items.Single().Id)
            .IsEqualTo("assigned");
        await Assert.That(await query.FindFlagAsync(arranged.Hidden, "assigned", CancellationToken.None)).IsNull();
        await Assert.That((await query.ReadAsync(new ReviewQuery(arranged.Hidden), CancellationToken.None)).Flags.Items).IsEmpty();
        await Assert.That(() => issues.GetTargetAsync(arranged.Hidden, retained.Id, CancellationToken.None))
            .ThrowsExactly<ReviewNotFoundException>();
        await Assert.That(() => issues.OpenAsync(new(arranged.Hidden, retained.Id, "revision-follow-up", Guid.NewGuid(),
            "Issue title", "Body", RepositoryVisibility.Private, provider.Identity.NativeRepositoryId), CancellationToken.None))
            .ThrowsExactly<ReviewNotFoundException>();
        await Assert.That(provider.Dispatches).IsEqualTo(0);

        FindingIssueTarget target = await issues.GetTargetAsync(arranged.Permitted, retained.Id, CancellationToken.None);
        await Assert.That(target.WebUrl).IsEqualTo(provider.Url);
        await Assert.That(provider.Resolutions).IsEqualTo(custom ? 0 : 1);
        FindingIssueReceipt receipt = await issues.OpenAsync(new(arranged.Permitted, retained.Id, "revision-follow-up", Guid.NewGuid(),
            "Issue title", "Body", RepositoryVisibility.Private, target.NativeRepositoryId), CancellationToken.None);
        await Assert.That(receipt.Status).IsEqualTo(FindingIssueStatus.Opened);
        await Assert.That(receipt.Issue!.Repository).IsEqualTo(provider.Identity);
        await Assert.That(provider.Dispatches).IsEqualTo(1);
    }

    [Test]
    [Arguments(false, "MOD101", "Rejected")]
    [Arguments(true, "MOD102", "Unknown")]
    [Property("Requirement", "BR-REVIEW-ISSUES")]
    public async Task RegisteredIssueTarget_WhenFirstPinFails_ReportsItsOutcomeWithoutDispatch(bool lostAcknowledgement, string code, string outcome)
    {
        Arrangement arranged = await ArrangeAsync(_directory);
        var probe = new FollowUpProvider();
        CancellationToken token = CancellationToken.None;
        await using ServiceProvider host = Compose(arranged.Path, WorkspaceAccess.Unrestricted);
        IWorkspaceCatalogQueryService catalog = host.GetRequiredService<IWorkspaceCatalogQueryService>();
        var findings = new FindingService(host.GetRequiredService<IFindingStorageService>(), catalog, TimeProvider.System);
        FindingResponse finding = await findings.RegisterAsync(Request("pin-failure", arranged.PermittedRepository), token);
        await using EpicDbContext db = EpicDbContextFactory.Create(arranged.Path);
        var storage = new ServiceCollection();
        storage.AddWorkspacePersistence(arranged.Path, WorkspaceAccess.Unrestricted);
        if (lostAcknowledgement)
        {
            var acknowledgement = new LostSqliteCommitAcknowledgement();
            acknowledgement.AttachTo(storage);
            acknowledgement.Arm();
        }
        else
        {
            await db.Database.ExecuteSqlRawAsync("""
                CREATE TRIGGER RejectFirstPin BEFORE INSERT ON RepositoryRemotes
                BEGIN SELECT RAISE(ABORT, 'Test pin save blocked'); END;
                """, token);
        }

        await using ServiceProvider pinHost = storage.BuildServiceProvider();
        var issues = new FindingIssueService(host.GetRequiredService<IFindingPublicationTargetReader>(),
            host.GetRequiredService<IFindingIssuePublicationStorage>(), catalog, new ReviewsWorkspaceAssignments(catalog),
            probe, probe, TimeProvider.System, pinHost.GetRequiredService<IWorkspaceRepositoryIdentityStore>());
        var command = new OpenFindingIssue(arranged.Permitted, finding.Id, "revision-pin-failure", Guid.NewGuid(), "Issue title", "Body", RepositoryVisibility.Private, probe.Identity.NativeRepositoryId);
        var module = new ReviewsModule(NoDatabase.Path);
        module.AttachToApp("ui://test/workspace");
        Task<CallToolResult> Invoke(string tool, object arguments) => RegisteredTools.InvokeAsync(module, services =>
        {
            module.ConfigureServices(services);
            services.AddSingleton(catalog);
            services.AddSingleton<IFindingIssueService>(issues);
            services.AddSingleton<ICapabilityAuthorization>(new CapabilityAuthorization(null));
        }, tool, arguments, token);

        CallToolResult target = await Invoke("reviews_finding_issue_target", new { command.WorkspaceId, command.FindingId });

        await Assert.That(target.IsError).IsTrue();
        await Assert.That(((TextContentBlock)target.Content.Single()).Text).StartsWith(code + ": ");
        await Assert.That(target.StructuredContent).IsNull();
        await Assert.That(ToolResults.WriteOutcomeOf(target)?.ToString()).IsEqualTo(outcome);
        await Assert.That(probe.Resolutions).IsEqualTo(1);
        await Assert.That(probe.Dispatches).IsEqualTo(0);

        var reopened = new SqliteWorkspaceCatalogQueryService(arranged.Path);
        IReadOnlyList<HostedRepository> pins = reopened.FindRepository(arranged.PermittedRepository)!.HostedRepositories;
        var arguments = new
        {
            command.WorkspaceId,
            command.FindingId,
            command.RevisionId,
            command.OperationKey,
            command.Title,
            command.Body,
            command.ConfirmedVisibility,
            command.ConfirmedRepositoryId
        };
        if (lostAcknowledgement)
        {
            await Assert.That(pins.Single().Identity).IsEqualTo(probe.Identity);
            await Assert.That((await Invoke("reviews_finding_issue_target", new { command.WorkspaceId, command.FindingId })).IsError == true).IsFalse();
            await Assert.That(probe.Dispatches).IsEqualTo(0);
        }
        else
        {
            await Assert.That(pins).IsEmpty();
            await Assert.That((await Invoke("reviews_finding_issue_open", arguments)).IsError).IsTrue();
            await Assert.That(probe.Dispatches).IsEqualTo(0);
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER RejectFirstPin", token);
            await Assert.That((await Invoke("reviews_finding_issue_target", new { command.WorkspaceId, command.FindingId })).IsError == true).IsFalse();
        }

        await Assert.That((await Invoke("reviews_finding_issue_open", arguments)).IsError == true).IsFalse();
        await Assert.That(probe.Dispatches).IsEqualTo(1);
    }

    /// <summary>
    /// Catches assignment lifetimes that cannot be held by the singleton Reviews readers at composition time.
    /// </summary>
    [Test]
    [Arguments(ServiceLifetime.Scoped)]
    [Arguments(ServiceLifetime.Transient)]
    public async Task Reviews_UnsupportedAssignmentLifetime_FailsDuringRegistration(ServiceLifetime lifetime)
    {
        IServiceCollection services = new ServiceCollection();
        services.Add(ServiceDescriptor.Describe(typeof(IWorkspaceRepositoryAssignments), _ => throw new InvalidOperationException(), lifetime));

        InvalidOperationException failure = (await Assert.That(() => services.AddReviewsPersistence("reviews.db"))
            .ThrowsExactly<InvalidOperationException>())!;
        await Assert.That(failure.Message).Contains("registered as a singleton", StringComparison.Ordinal);
    }

    [Test]
    public async Task Flags_LimitedHost_RegistersRevisesAndDecidesOnlyInPermittedWorkspaces()
    {
        // Arrange
        Arrangement arranged = await ArrangeAsync(_directory);
        await using ServiceProvider open = Sut(WorkspaceAccess.Unrestricted);
        await using ServiceProvider limited = Sut(WorkspaceAccess.Only(arranged.Permitted));
        RegisterFlag retained = FlagRequest("retained", arranged.Hidden, arranged.HiddenRepository);
        RegisteredFlag hidden = await Flags(open).RegisterAsync(retained, CancellationToken.None);
        FlagRegistrationService subject = Flags(limited);
        var decisions = new FlagDecisionService(limited.GetRequiredService<IFlagDecisionStorageService>(), TimeProvider.System);

        // Act
        Func<Task> act = () => subject.RegisterAsync(FlagRequest("new", arranged.Hidden, arranged.HiddenRepository), CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<ReviewValidationException>();
        // A hidden Flag gets the answer of a Flag that does not exist, whichever workspace the caller names.
        await Assert.That(() => subject.ReviseAsync(FlagRevision("retained", arranged.Permitted), CancellationToken.None)).ThrowsExactly<FlagNotFoundException>();
        await Assert.That(() => subject.ReviseAsync(FlagRevision("retained", arranged.Hidden), CancellationToken.None)).ThrowsExactly<FlagNotFoundException>();
        await Assert.That(() => subject.ReviseAsync(FlagRevision("absent", arranged.Permitted), CancellationToken.None)).ThrowsExactly<FlagNotFoundException>();
        await Assert.That(() => decisions.DecideAsync(Dismissal("retained", arranged.Permitted, hidden.RevisionId), CancellationToken.None)).ThrowsExactly<FlagNotFoundException>();
        await Assert.That(() => decisions.DecideAsync(Dismissal("retained", arranged.Hidden, hidden.RevisionId), CancellationToken.None)).ThrowsExactly<FlagNotFoundException>();
        await Assert.That(() => decisions.DecideAsync(Dismissal("absent", arranged.Permitted, hidden.RevisionId), CancellationToken.None)).ThrowsExactly<FlagNotFoundException>();

        await Assert.That(await Flags(open).RegisterAsync(retained, CancellationToken.None)).IsEqualTo(hidden);
        RegisteredFlag own = await subject.RegisterAsync(FlagRequest("own", arranged.Permitted, arranged.PermittedRepository), CancellationToken.None);
        RegisteredFlag revised = await subject.ReviseAsync(FlagRevision("own", arranged.Permitted), CancellationToken.None);
        await Assert.That(revised.RevisionId).IsNotEqualTo(own.RevisionId);
        await Assert.That((await decisions.DecideAsync(Dismissal("own", arranged.Permitted, revised.RevisionId), CancellationToken.None)).Verdict).IsEqualTo(FlagVerdict.Dismissed);
    }

    // SECURITY.md names this exception: Flag IDs are unique across the database, so the caller learns that one is in use.
    [Test]
    public async Task Flags_LimitedHost_IdentityRetainedInAHiddenWorkspace_IsRefusedAsConflict()
    {
        // Arrange
        Arrangement arranged = await ArrangeAsync(_directory);
        await using ServiceProvider open = Sut(WorkspaceAccess.Unrestricted);
        await using ServiceProvider limited = Sut(WorkspaceAccess.Only(arranged.Permitted));
        RegisterFlag retained = FlagRequest("taken", arranged.Hidden, arranged.HiddenRepository);
        RegisteredFlag hidden = await Flags(open).RegisterAsync(retained, CancellationToken.None);
        FlagRegistrationService subject = Flags(limited);

        // Act
        Func<Task> act = () => subject.RegisterAsync(FlagRequest("taken", arranged.Permitted, arranged.PermittedRepository), CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<ReviewConflictException>();

        await Assert.That(await Flags(open).RegisterAsync(retained, CancellationToken.None)).IsEqualTo(hidden);
        await Assert.That((await subject.RegisterAsync(FlagRequest("free", arranged.Permitted, arranged.PermittedRepository), CancellationToken.None)).Id).IsEqualTo("free");
    }

    /// <summary>
    /// Verifies Index reads and writes stay within the host's workspace permissions.
    /// </summary>
    [Test]
    public async Task Index_LimitedHost_ListsAndReadsOnlyPermittedWorkspaces()
    {
        // Arrange
        Arrangement arranged = await ArrangeAsync(_directory);
        IndexTestApplication open = OpenIndex(arranged.Path, WorkspaceAccess.Unrestricted);
        string permittedDocument = await UploadAsync(open, arranged.Permitted, "Permitted.md");
        string hiddenDocument = await UploadAsync(open, arranged.Hidden, "Hidden.md");
        IndexTestApplication subject = OpenIndex(arranged.Path, WorkspaceAccess.Only(arranged.Permitted));

        IndexCatalog catalog = await subject.Catalogs.CatalogAsync(CancellationToken.None);

        // Act
        Guid actual = (catalog.Workspaces.Single()).Id;

        // Assert
        await Assert.That(actual).IsEqualTo(arranged.Permitted);
        await Assert.That((catalog.Indexes.Single()).WorkspaceId).IsEqualTo(arranged.Permitted);
        IndexSources sources = await subject.Catalogs.SourcesAsync(arranged.Permitted, "research", CancellationToken.None);
        await Assert.That((sources.Folders.Single()).WorkspaceId).IsEqualTo(arranged.Permitted);
        await Assert.That((sources.Documents.Single()).Id).IsEqualTo(permittedDocument);
        await Assert.That(() => subject.Catalogs.SourcesAsync(arranged.Hidden, "research", CancellationToken.None)).ThrowsExactly<IndexNotFoundException>();
        await Assert.That(await subject.Documents.ReadMarkdownAsync(arranged.Permitted, "research", permittedDocument, CancellationToken.None)).IsEqualTo("# Permitted.md\n");
        await Assert.That(() => subject.Documents.ReadMarkdownAsync(arranged.Hidden, "research", hiddenDocument, CancellationToken.None)).ThrowsExactly<IndexNotFoundException>();
        await Assert.That(() => subject.Catalogs.CreateIndexAsync(arranged.Hidden, "other", "Other", "", CancellationToken.None)).ThrowsExactly<IndexNotFoundException>();
        await Assert.That(() => subject.Dossiers.ListDossiersAsync(arranged.Hidden, "research", CancellationToken.None)).ThrowsExactly<IndexNotFoundException>();
        await Assert.That(((await open.Catalogs.SourcesAsync(arranged.Hidden, "research", CancellationToken.None)).Documents.Single()).Id).IsEqualTo(hiddenDocument);
    }

    /// <summary>
    /// Rejects summary request handles from workspaces outside the host's permissions.
    /// </summary>
    [Test]
    public async Task IndexSummaries_LimitedHost_RejectsRequestHandlesForHiddenWorkspaces()
    {
        // Arrange
        Arrangement arranged = await ArrangeAsync(_directory);
        IndexTestApplication open = OpenIndex(arranged.Path, WorkspaceAccess.Unrestricted);
        Guid permitted = (await open.Summaries.RequestSummaryAsync(arranged.Permitted, "research", await UploadAsync(open, arranged.Permitted, "Permitted.md"), false, CancellationToken.None)).RequestId;
        Guid hidden = (await open.Summaries.RequestSummaryAsync(arranged.Hidden, "research", await UploadAsync(open, arranged.Hidden, "Hidden.md"), false, CancellationToken.None)).RequestId;
        IndexTestApplication subject = OpenIndex(arranged.Path, WorkspaceAccess.Only(arranged.Permitted));

        // Act
        var actual = await subject.Summaries.ReadSummaryAsync(permitted, CancellationToken.None);

        // Assert
        await Assert.That(actual).IsEqualTo("# Permitted.md\n");
        await Assert.That(() => subject.Summaries.ReadSummaryAsync(hidden, CancellationToken.None)).ThrowsExactly<IndexNotFoundException>();
        await Assert.That(() => subject.Summaries.SummaryStatusAsync(hidden, CancellationToken.None)).ThrowsExactly<IndexNotFoundException>();
        await Assert.That(() => subject.Summaries.SaveSummary(hidden, ["Written by a limited host."], null)).ThrowsExactly<IndexNotFoundException>();
        await Assert.That((await open.Summaries.SummaryStatusAsync(hidden, CancellationToken.None)).Completed).IsFalse();
        await Assert.That(await open.Summaries.ReadSummaryAsync(hidden, CancellationToken.None)).IsEqualTo("# Hidden.md\n");
    }

    [Test]
    public async Task ProviderConnections_LimitedHost_ListsFindsAndRegistersOnlyForPermittedWorkspaces()
    {
        // Arrange
        Arrangement arranged = await ArrangeAsync(_directory);
        await using ServiceProvider open = Sut(WorkspaceAccess.Unrestricted);
        await using ServiceProvider limited = Sut(WorkspaceAccess.Only(arranged.Permitted));
        IWorkspaceProviderConnections all = open.GetRequiredService<IWorkspaceProviderConnections>();
        WorkspaceProviderConnection retained = all.Register(arranged.Hidden, "GitHub", new Uri("https://github.com"), default)!;
        IWorkspaceProviderConnections subject = limited.GetRequiredService<IWorkspaceProviderConnections>();

        // Act
        WorkspaceProviderConnection[] actual = subject.List(arranged.Hidden, default);

        // Assert
        await Assert.That(actual).IsEmpty();
        await Assert.That(subject.Find(arranged.Hidden, retained.Id, default)).IsNull();
        await Assert.That(subject.Register(arranged.Hidden, "AzureDevOps", new Uri("https://dev.azure.com/acme"), default)).IsNull();
        await Assert.That((all.List(arranged.Hidden, default).Single()).Id).IsEqualTo(retained.Id);

        // A connection belongs to the workspace that registered it, so a permitted workspace of the same organization does not get it.
        await Assert.That(subject.List(arranged.Permitted, default)).IsEmpty();
        await Assert.That(subject.Find(arranged.Permitted, retained.Id, default)).IsNull();

        // The permitted workspace registers the same endpoint itself and gets it under the one identity of that endpoint.
        WorkspaceProviderConnection own = subject.Register(arranged.Permitted, "GitHub", new Uri("https://github.com"), default)!;
        await Assert.That(own).IsEqualTo(retained with { WorkspaceId = arranged.Permitted });
        await Assert.That(subject.List(arranged.Permitted, default).Single()).IsEqualTo(own);
        await Assert.That(subject.Find(arranged.Permitted, retained.Id, default)).IsEqualTo(own);
    }

    [Test]
    public async Task WorkspaceFolders_LimitedHost_ReadsAndSavesOnlyForPermittedWorkspacesAndStillCountsEveryTakenFolder()
    {
        // Arrange
        Arrangement arranged = await ArrangeAsync(_directory);
        await using ServiceProvider open = Sut(WorkspaceAccess.Unrestricted);
        await using ServiceProvider limited = Sut(WorkspaceAccess.Only(arranged.Permitted));
        IWorkspaceFolderStorage all = open.GetRequiredService<IWorkspaceFolderStorage>();
        string taken = Path.Combine(_directory.Path, "hidden-folder");
        await Assert.That(all.Save(arranged.Hidden, WorkspaceLayout.Create(taken), default)).IsEqualTo(WorkspaceFolderSaveOutcome.Saved);
        IWorkspaceFolderStorage subject = limited.GetRequiredService<IWorkspaceFolderStorage>();

        // Act
        StoredWorkspaceFolder? actual = subject.Find(arranged.Hidden, default);

        // Assert
        await Assert.That(actual).IsNull();
        await Assert.That(subject.Save(arranged.Hidden, WorkspaceLayout.Create(Path.Combine(_directory.Path, "other")), default)).IsEqualTo(WorkspaceFolderSaveOutcome.WorkspaceUnavailable);
        await Assert.That(subject.Save(arranged.Hidden, null, default)).IsEqualTo(WorkspaceFolderSaveOutcome.WorkspaceUnavailable);
        await Assert.That(subject.OtherFolders(arranged.Hidden, default)).IsEmpty();
        await Assert.That(all.Find(arranged.Hidden, default)).IsEqualTo(new StoredWorkspaceFolder(taken, false));

        // The hidden workspace's folder still counts for the permitted one, because both share the host's disk.
        await Assert.That(subject.Save(arranged.Permitted, WorkspaceLayout.Create(Path.Combine(taken, "inner")), default)).IsEqualTo(WorkspaceFolderSaveOutcome.FolderUnavailable);
        await Assert.That(subject.Find(arranged.Permitted, default)).IsEqualTo(new StoredWorkspaceFolder(null, false));
        string own = Path.Combine(_directory.Path, "permitted-folder");
        await Assert.That(subject.Save(arranged.Permitted, WorkspaceLayout.Create(own), default)).IsEqualTo(WorkspaceFolderSaveOutcome.Saved);
        await Assert.That(subject.Find(arranged.Permitted, default)).IsEqualTo(new StoredWorkspaceFolder(own, false));
    }

    [Test]
    public async Task HostedCheckouts_LimitedHost_ReadsAndBindsOnlyInPermittedWorkspaces()
    {
        // Arrange
        Arrangement arranged = await ArrangeAsync(_directory);
        await using ServiceProvider open = Sut(WorkspaceAccess.Unrestricted);
        await using ServiceProvider limited = Sut(WorkspaceAccess.Only(arranged.Permitted));
        IWorkspaceProviderConnections connections = open.GetRequiredService<IWorkspaceProviderConnections>();
        Guid connection = connections.Register(arranged.Hidden, "GitHub", new Uri("https://github.com"), default)!.Id;
        var observed = new HostedRemoteIdentity(new("github", "https://github.com/acme", "42"), "acme/billing", new Uri("https://github.com/acme/billing.git"));
        IWorkspaceHostedRemoteStore subject = limited.GetRequiredService<IWorkspaceHostedRemoteStore>();

        // Act
        HostedCheckoutSnapshot? actual = subject.ReadCheckout(arranged.Hidden, arranged.HiddenRepository, default);

        // Assert
        await Assert.That(actual).IsNull();
        IWorkspaceHostedRemoteStore unrestricted = open.GetRequiredService<IWorkspaceHostedRemoteStore>();
        HostedCheckoutSnapshot hidden = (await Assert.That(unrestricted.ReadCheckout(arranged.Hidden, arranged.HiddenRepository, default)).IsTypeOf<HostedCheckoutSnapshot>())!;
        await Assert.That(hidden.Path).IsEqualTo("C:/checkouts/hidden");
        await Assert.That(subject.TryBind(arranged.Hidden, arranged.HiddenRepository, hidden, connection, observed, default)).IsEqualTo(HostedBindOutcome.Rejected);
        IWorkspaceCatalogQueryService catalog = open.GetRequiredService<IWorkspaceCatalogQueryService>();
        await Assert.That(catalog.FindRepository(arranged.HiddenRepository)!.HostedRepositories).IsEmpty();

        HostedCheckoutSnapshot permitted = (await Assert.That(subject.ReadCheckout(arranged.Permitted, arranged.PermittedRepository, default)).IsTypeOf<HostedCheckoutSnapshot>())!;
        await Assert.That(permitted.Path).IsEqualTo("C:/checkouts/permitted");
        await Assert.That(subject.TryBind(arranged.Permitted, arranged.HiddenRepository, hidden, connection, observed, default)).IsEqualTo(HostedBindOutcome.Changed);

        // The endpoint is the hidden workspace's so far, and a checkout is not bound to the endpoint of another workspace.
        await Assert.That(subject.TryBind(arranged.Permitted, arranged.PermittedRepository, permitted, connection, observed, default)).IsEqualTo(HostedBindOutcome.Rejected);
        await Assert.That(catalog.FindRepository(arranged.PermittedRepository)!.HostedRepositories).IsEmpty();
        await Assert.That(connections.Register(arranged.Permitted, "GitHub", new Uri("https://github.com"), default)!.Id).IsEqualTo(connection);
        await Assert.That(subject.TryBind(arranged.Permitted, arranged.PermittedRepository, permitted, connection, observed, default)).IsEqualTo(HostedBindOutcome.Bound);
        HostedCheckoutSnapshot pinned = (await Assert.That(subject.ReadCheckout(arranged.Permitted, arranged.PermittedRepository, default)).IsTypeOf<HostedCheckoutSnapshot>())!;
        HostedRemoteIdentity transferred = observed with
        {
            Identity = observed.Identity with { Organization = "https://github.com/new-owner" },
            Locator = "new-owner/billing",
            CloneUrl = new Uri("https://github.com/new-owner/billing.git")
        };
        await Assert.That(subject.TryBind(arranged.Permitted, arranged.PermittedRepository, pinned, connection, transferred, default)).IsEqualTo(HostedBindOutcome.Bound);
        await Assert.That(subject.TryBind(arranged.Permitted, arranged.PermittedRepository, pinned, connection, observed, default)).IsEqualTo(HostedBindOutcome.Changed);
        await Assert.That((catalog.FindRepository(arranged.PermittedRepository)!.HostedRepositories.Single()).Identity).IsEqualTo(transferred.Identity);
        await Assert.That(catalog.FindRepository(arranged.HiddenRepository)!.HostedRepositories).IsEmpty();
    }

    [Test]
    [EpicRequirement("designer-domain-definitions")]
    public async Task Designer_LimitedHost_ReadsAndWritesOnlyInPermittedWorkspacesWithoutContactingAProvider()
    {
        // Arrange
        Arrangement arranged = await ArrangeAsync(_directory);
        await using ServiceProvider open = ComposeDesigner(arranged.Path, WorkspaceAccess.Unrestricted);
        await using ServiceProvider limited = ComposeDesigner(arranged.Path, WorkspaceAccess.Only(arranged.Permitted));
        var input = new DomainInput("Pricing", "Prices energy contracts.", null, null, null, "Draft");
        var narrative = new ScenarioNarrative("Sell energy", new([], []), new("Sales", "A request arrives", [], []), [], [], [], "");
        string hidden = (await open.GetRequiredService<IDesignerDefinitions>().SaveDomainAsync(arranged.Hidden, null, input, default)).Id;
        await open.GetRequiredService<IDesignerProcesses>().SaveScenarioAsync(new(arranged.Hidden, hidden, "sell", "Sell", narrative), default);
        Guid connection = (await open.GetRequiredService<IDesignerSources>()
            .RegisterProviderAsync(new(arranged.Hidden, "github", new Uri("https://github.com")), default)).Id;
        IDesignerDefinitions definitions = limited.GetRequiredService<IDesignerDefinitions>();
        IDesignerProcesses processes = limited.GetRequiredService<IDesignerProcesses>();
        IDesignerSources sources = limited.GetRequiredService<IDesignerSources>();
        IDesignerEvidence evidence = limited.GetRequiredService<IDesignerEvidence>();
        IDesignerTraces traces = limited.GetRequiredService<IDesignerTraces>();
        IDesignerWorkItems workItems = limited.GetRequiredService<IDesignerWorkItems>();

        // Act
        // Every answer for a hidden workspace is the answer for a workspace that does not exist.
        Func<Task> act = () => definitions.ListDomainsAsync(arranged.Hidden, default);

        // Assert
        await Assert.That(act).ThrowsExactly<DesignerNotFoundException>();
        await Assert.That(() => definitions.ReadDomainAsync(arranged.Hidden, hidden, default)).ThrowsExactly<DesignerNotFoundException>();
        await Assert.That(() => definitions.SaveDomainAsync(arranged.Hidden, null, input, default)).ThrowsExactly<DesignerNotFoundException>();
        await Assert.That(() => definitions.SaveDomainAsync(arranged.Hidden, hidden, input with { ExpectedVersion = 0 }, default)).ThrowsExactly<DesignerNotFoundException>();
        await Assert.That(() => processes.ListScenariosAsync(arranged.Hidden, hidden, default)).ThrowsExactly<DesignerNotFoundException>();
        await Assert.That(() => processes.SaveScenarioAsync(new(arranged.Hidden, hidden, "sell", "Changed", narrative, 0), default)).ThrowsExactly<DesignerNotFoundException>();
        await Assert.That(() => processes.ListFlowsAsync(arranged.Hidden, hidden, default)).ThrowsExactly<DesignerNotFoundException>();
        await Assert.That(() => limited.GetRequiredService<IDesignerRequirements>().ListRequirementsAsync(arranged.Hidden, default)).ThrowsExactly<DesignerNotFoundException>();
        await Assert.That(() => sources.ListProvidersAsync(arranged.Hidden, default)).ThrowsExactly<DesignerNotFoundException>();
        await Assert.That(() => sources.RegisterProviderAsync(new(arranged.Hidden, "github", new Uri("https://github.com")), default)).ThrowsExactly<DesignerNotFoundException>();
        await Assert.That(() => sources.RegisterSourceAsync(new(arranged.Hidden, connection, "acme/billing"), default)).ThrowsExactly<DesignerNotFoundException>();
        await Assert.That(() => sources.ListSourcesAsync(arranged.Hidden, default)).ThrowsExactly<DesignerNotFoundException>();
        await Assert.That(() =>
            sources.BindCheckoutAsync(arranged.Hidden, arranged.HiddenRepository, Guid.NewGuid(), default)).ThrowsExactly<DesignerNotFoundException>();
        await Assert.That(() => evidence.ReadUpdateAsync(arranged.Hidden, Guid.NewGuid(), default)).ThrowsExactly<DesignerNotFoundException>();
        await Assert.That(() => traces.ReadScenarioTraceAsync(arranged.Hidden, hidden, "sell", default)).ThrowsExactly<DesignerNotFoundException>();
        await Assert.That(() => traces.ReadRequirementAsync(arranged.Hidden, "REQ-01", default)).ThrowsExactly<DesignerNotFoundException>();
        await Assert.That(() => workItems.ReadScenarioAsync(arranged.Hidden, hidden, "sell", default)).ThrowsExactly<DesignerNotFoundException>();
        await Assert.That(() => workItems.LinkScenarioAsync(arranged.Hidden, hidden, "sell", connection, "42", default)).ThrowsExactly<DesignerNotFoundException>();

        // A hidden domain is not reachable through a permitted workspace either.
        await Assert.That(() => definitions.ReadDomainAsync(arranged.Permitted, hidden, default)).ThrowsExactly<DesignerNotFoundException>();
        await Assert.That(() => processes.ListScenariosAsync(arranged.Permitted, hidden, default)).ThrowsExactly<DesignerNotFoundException>();
        await Assert.That(() => processes.SaveScenarioAsync(new(arranged.Permitted, hidden, "new", "New", narrative), default)).ThrowsExactly<DesignerNotFoundException>();

        await Assert.That(((await open.GetRequiredService<IDesignerProcesses>().ListScenariosAsync(arranged.Hidden, hidden, default)).Single()).Title).IsEqualTo("Sell");
        await Assert.That((await open.GetRequiredService<IDesignerDefinitions>().ReadDomainAsync(arranged.Hidden, hidden, default)).Domain.Version).IsEqualTo(0);
        string permitted = (await definitions.SaveDomainAsync(arranged.Permitted, null, input, default)).Id;
        await Assert.That(((await definitions.ListDomainsAsync(arranged.Permitted, default)).Single()).Id).IsEqualTo(permitted);
        await Assert.That(await processes.ListScenariosAsync(arranged.Permitted, permitted, default)).IsEmpty();
    }

    private static RegisterFindingRequest Request(string name, Guid repository) =>
        new(name, "FindingResponse " + name, "Description " + name, "owner", "repo", "revision-" + name, 1, "High", "", repository);

    private static FlagRegistrationService Flags(ServiceProvider host) => new(host.GetRequiredService<IFlagRegistrationStorageService>(),
        host.GetRequiredService<IWorkspaceCatalogQueryService>(), TimeProvider.System, LocalOnlyHostedCommitVerifier.Instance);

    private static RegisterFlag FlagRequest(string id, Guid workspace, Guid repository) => new(id, workspace, repository, "Flag title", "Flag description",
        "Raiser", ReviewTestData.Source.Commit, new EvidencePayload(new("Flag reporter")), SeverityLevel.Low, "Flag report", Branch: ReviewTestData.Source.Branch);

    private static ReviseFlag FlagRevision(string id, Guid workspace) => new(id, workspace, "revision-two", "Revised title", "Revised description",
        new EvidencePayload(new("Flag reporter")), SeverityLevel.Low, "Revised report");

    private static DecideFlag Dismissal(string id, Guid workspace, string revision) => new(workspace, id, revision, FlagVerdict.Dismissed, "Decider");

    private static IndexTestApplication OpenIndex(string path, WorkspaceAccess access) =>
        new(new IndexTestStore(path, new SqliteWorkspaceCatalogQueryService(path, access)));

    private static async Task<string> UploadAsync(IndexTestApplication index, Guid workspace, string fileName)
    {
        await index.Catalogs.CreateIndexAsync(workspace, "research", "Research", "", CancellationToken.None);
        Guid folder = (await index.Catalogs.CreateFolderAsync(workspace, "research", "Sources", CancellationToken.None)).Id;
        string content = Convert.ToBase64String(Encoding.UTF8.GetBytes("# " + fileName + "\n"));
        return (await index.Documents.UploadAsync(new(Guid.NewGuid(), new(workspace, "research"), folder, fileName, content, null, null),
            CancellationToken.None)).Receipt.DocumentId;
    }

    private static ServiceProvider Compose(string path, WorkspaceAccess access, IWorkspaceRepositoryAssignments? assignments = null)
    {
        var services = new ServiceCollection();
        if (assignments is not null)
        {
            services.AddSingleton(assignments);
        }
        services.AddWorkspacePersistence(path, access);
        services.AddSingleton<IWorkspaceFolderFiles, Epic.Infra.Git.WorkspaceFolderFiles>();
        services.AddReviewsPersistence(path);
        services.AddIndexDataSql(path);
        services.AddSingleton<WorkspaceContextLinks>();
        return services.BuildServiceProvider();
    }

    // The Designer application over the production storage registrations, with a hosted reader that fails
    // the test when a workflow reaches a provider.
    private static ServiceProvider ComposeDesigner(string path, WorkspaceAccess access)
    {
        var services = new ServiceCollection();
        services.AddWorkspacePersistence(path, access);
        services.AddLogging();
        services.AddSingleton<IHostedGitSourceReader, UnreachableGitReader>();
        services.AddSingleton<IWorkspaceCheckoutOriginReader, GitOriginQueryService>();
        services.AddSingleton<IWorkspaceHostedCheckoutBinding, WorkspaceHostedCheckoutBinding>();
        LocalDesignerModule.Create(path).ConfigureServices(services);
        return services.BuildServiceProvider();
    }

    private sealed class UnreachableGitReader : IHostedGitSourceReader
    {
        public Uri NormalizeServiceUrl(string provider, Uri serviceUrl) => serviceUrl;

        public Task<ResolvedHostedRepository> ResolveAsync(WorkspaceProviderConnection connection, string locator, CancellationToken cancellationToken) =>
            throw Contacted();

        public Task<ResolvedHostedRepository> ResolveAsync(WorkspaceProviderConnection connection, Epic.Designer.Domain.GitRepositorySource source,
            CancellationToken cancellationToken) => throw Contacted();

        public Task<string> ReadHeadAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string refName,
            CancellationToken cancellationToken) => throw Contacted();

        public Task<Epic.Designer.Domain.CodeLocation[]> ReadLocationsAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository,
            Epic.Designer.Domain.GitSourceBaseline baseline, CodeLocationInput[] locations, CancellationToken cancellationToken) => throw Contacted();

        private static InvalidOperationException Contacted() => new("A limited host must not contact a provider for a hidden workspace.");
    }

    private static async Task<Arrangement> ArrangeAsync(TemporaryDirectory directory)
    {
        string path = Path.Combine(directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
        var arranged = new Arrangement(path, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        string organization = s_organization.ToString("D");
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        foreach ((Guid workspace, Guid repository, string name) in new[]
        {
            (arranged.Permitted, arranged.PermittedRepository, "permitted"),
            (arranged.Hidden, arranged.HiddenRepository, "hidden")
        })
        {
            db.InsertWorkspace(workspace.ToString("D"), organization, name, name);
            db.InsertRepository(repository.ToString("D"), organization, workspace.ToString("D"), "Local");
            db.InsertCheckout(repository.ToString("D"), workspace.ToString("D"), organization, name, name.ToUpperInvariant(), "C:/checkouts/" + name);
        }

        return arranged;
    }

    private sealed class FixedAssignments(RepositoryCheckout checkout) : IWorkspaceRepositoryAssignments
    {
        public IReadOnlyList<RepositoryCheckout> ListRepositories(Guid workspaceId, Guid? organizationId = null,
            CancellationToken cancellationToken = default) => [checkout with { WorkspaceId = workspaceId }];
    }

    private sealed class FollowUpProvider : IGitOriginQueryService, IRepositoryIssueService
    {
        internal ProviderRepositoryDto Identity { get; } = new("github", "https://github.com/acme", "42");
        internal Uri Url { get; } = new("https://github.com/acme/assigned");
        internal int Dispatches { get; private set; }
        internal int Resolutions { get; private set; }

        public Task<string> GetOriginAsync(string? checkoutPath, CancellationToken cancellationToken) => Task.FromResult(Url.AbsoluteUri);

        public Task<IssueTargetDto> ResolveTargetAsync(string origin, CancellationToken cancellationToken)
        {
            Resolutions++;
            return GetTargetAsync(origin, Identity, cancellationToken);
        }

        public Task<IssueTargetDto> GetTargetAsync(string origin, ProviderRepositoryDto repository, CancellationToken cancellationToken)
        {
            if (repository != Identity)
            {
                throw new InvalidOperationException("The assigned checkout must use its retained hosted metadata.");
            }
            return Task.FromResult(new IssueTargetDto(repository, RepositoryVisibility.Private, true, Url));
        }

        public Task<IssueReferenceDto> CreateAsync(string origin, ProviderRepositoryDto repository, RepositoryVisibility confirmedVisibility,
            IssueDraftDto draft, CancellationToken cancellationToken)
        {
            Dispatches++;
            return Task.FromResult(new IssueReferenceDto(repository, 17, "17", new Uri(Url.AbsoluteUri + "/issues/17")));
        }
    }

    private sealed record Arrangement(string Path, Guid Permitted, Guid Hidden, Guid PermittedRepository, Guid HiddenRepository);
}
