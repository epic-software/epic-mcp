using System.Text;
using Epic.Database.Migrations;
using Epic.Designer;
using Epic.Designer.Contracts;
using Epic.Index;
using Epic.Index.Data.Sql;
using Epic.Infra.Git;
using Epic.Modules.Designer;
using Epic.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Domain;
using Epic.Reviews.Findings;
using Epic.Testing;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using WorkspaceAggregate = Epic.Workspace.Domain.Workspace;

namespace Epic.ContractTests;

/// <summary>
/// Verifies that a host limited to selected workspaces cannot reach the others through any SQL adapter.
/// </summary>
/// <remarks>
/// Each test arranges one permitted and one hidden workspace through an unlimited composition, then
/// reads through a composition limited to the permitted workspace. Both use the production registrations.
/// </remarks>
[Trait("Requirement", "workspace-access")]
public sealed class WorkspaceAccessTests
{
    private static readonly Guid s_organization = WorkspaceCatalogScope.OrganizationId;

    [Fact]
    public async Task Catalog_LimitedHost_HidesOtherWorkspacesAndTheirRepositories()
    {
        using var directory = new TemporaryDirectory();
        Arrangement arranged = await ArrangeAsync(directory);
        IWorkspaceCatalogQueryService subject = new SqliteWorkspaceCatalogQueryService(arranged.Path, WorkspaceAccess.Only(arranged.Permitted));

        Assert.True(subject.Access.IsRestricted);
        Assert.Equal(new[] { arranged.Permitted }, subject.ListWorkspaces().Select(row => row.Id));
        Assert.Equal(new[] { arranged.Permitted }, subject.ListWorkspaces(s_organization).Select(row => row.Id));
        Assert.Null(subject.FindWorkspace(arranged.Hidden));
        Assert.Empty(subject.ListRepositories(arranged.Hidden));
        Assert.Null(subject.FindRepository(arranged.HiddenRepository));
        Assert.Equal(arranged.PermittedRepository, Assert.Single(subject.ListRepositories(arranged.Permitted)).RepositoryId);
        Assert.NotNull(subject.FindRepository(arranged.PermittedRepository));
    }

    [Fact]
    public async Task Catalog_EmptyLimit_HidesEveryWorkspace()
    {
        using var directory = new TemporaryDirectory();
        Arrangement arranged = await ArrangeAsync(directory);
        IWorkspaceCatalogQueryService subject = new SqliteWorkspaceCatalogQueryService(arranged.Path, WorkspaceAccess.Only());

        Assert.Empty(subject.ListWorkspaces());
        Assert.Null(subject.FindWorkspace(arranged.Permitted));
        Assert.Empty(subject.ListRepositories(arranged.Permitted));
        Assert.Null(subject.FindRepository(arranged.PermittedRepository));
    }

    [Fact]
    public async Task Catalog_UnlimitedHost_KeepsEveryWorkspaceVisible()
    {
        using var directory = new TemporaryDirectory();
        Arrangement arranged = await ArrangeAsync(directory);
        IWorkspaceCatalogQueryService subject = new SqliteWorkspaceCatalogQueryService(arranged.Path);

        Assert.False(subject.Access.IsRestricted);
        Assert.Equal(2, subject.ListWorkspaces().Count);
        Assert.NotNull(subject.FindWorkspace(arranged.Hidden));
        Assert.NotNull(subject.FindRepository(arranged.HiddenRepository));
    }

    [Fact]
    public async Task Registration_LimitedHost_ListsResolvesAndRegistersOnlyPermittedWorkspaces()
    {
        using var directory = new TemporaryDirectory();
        Arrangement arranged = await ArrangeAsync(directory);
        await using ServiceProvider open = Compose(arranged.Path, WorkspaceAccess.Unrestricted);
        await using ServiceProvider limited = Compose(arranged.Path, WorkspaceAccess.Only(arranged.Permitted));
        IWorkspaceRegistrationStorageService subject = limited.GetRequiredService<IWorkspaceRegistrationStorageService>();

        Assert.Equal(new[] { arranged.Permitted }, subject.List(s_organization).Select(workspace => workspace.Id));
        Assert.Equal("C:/checkouts/permitted", subject.CheckoutPath(s_organization, arranged.Permitted, arranged.PermittedRepository));
        Assert.Null(subject.CheckoutPath(s_organization, arranged.Hidden, arranged.HiddenRepository));
        Assert.Equal("C:/checkouts/hidden", open.GetRequiredService<IWorkspaceRegistrationStorageService>()
            .CheckoutPath(s_organization, arranged.Hidden, arranged.HiddenRepository));
        Assert.Throws<WorkspaceSetupException>(() => subject.TryRegister(
            new WorkspaceAggregate(Guid.NewGuid(), s_organization, "another", "Another"), new Dictionary<Guid, (string, string?)>(), default));
        Assert.Equal(2, open.GetRequiredService<IWorkspaceRegistrationStorageService>().List(s_organization).Length);
    }

    [Fact]
    public async Task ContextLinks_LimitedHost_ProtectsHiddenBindingsAndAllowsVisibleLinks()
    {
        using var directory = new TemporaryDirectory();
        Arrangement arranged = await ArrangeAsync(directory);
        await using ServiceProvider open = Compose(arranged.Path, WorkspaceAccess.Unrestricted);
        await using ServiceProvider limited = Compose(arranged.Path, WorkspaceAccess.Only(arranged.Permitted));
        var context = new WorkspaceContextInput("host/account", "thread");
        open.GetRequiredService<WorkspaceContextLinks>().Link(arranged.Hidden, context, "thread", default);
        WorkspaceContextLinks subject = limited.GetRequiredService<WorkspaceContextLinks>();

        Assert.Null(subject.Resolve(context, default).WorkspaceId);
        Assert.Throws<WorkspaceSetupException>(() => subject.Link(arranged.Hidden, new("host/account", "other-thread"), "thread", default));
        Assert.Equal(arranged.Hidden, open.GetRequiredService<WorkspaceContextLinks>().Resolve(context, default).WorkspaceId);
        Assert.Throws<ArgumentException>(() => subject.Link(arranged.Permitted, context, "thread", default));
        Assert.Throws<ArgumentException>(() => subject.Unlink(context, "thread", default));
        Assert.Equal(arranged.Hidden, open.GetRequiredService<WorkspaceContextLinks>().Resolve(context, default).WorkspaceId);
        Assert.Equal(arranged.Permitted, subject.Link(arranged.Permitted, new("host/account", "visible-thread"), "thread", default).WorkspaceId);
    }

    [Fact]
    public async Task Findings_LimitedHost_ReadsAndRegistersOnlyInPermittedWorkspaces()
    {
        using var directory = new TemporaryDirectory();
        Arrangement arranged = await ArrangeAsync(directory);
        await using ServiceProvider open = Compose(arranged.Path, WorkspaceAccess.Unrestricted);
        await using ServiceProvider limited = Compose(arranged.Path, WorkspaceAccess.Only(arranged.Permitted));
        var all = new FindingService(open.GetRequiredService<IFindingStorageService>(), open.GetRequiredService<IWorkspaceCatalogQueryService>(), TimeProvider.System);
        FindingResponse permitted = await all.RegisterAsync(Request("permitted", arranged.PermittedRepository), CancellationToken.None);
        FindingResponse hidden = await all.RegisterAsync(Request("hidden", arranged.HiddenRepository), CancellationToken.None);
        var subject = new FindingService(limited.GetRequiredService<IFindingStorageService>(), limited.GetRequiredService<IWorkspaceCatalogQueryService>(), TimeProvider.System);

        Assert.Equal(new[] { permitted.Id }, (await subject.QueryAsync(null, CancellationToken.None)).Select(finding => finding.Id));
        Assert.Empty(await subject.QueryAsync("hidden", CancellationToken.None));
        Assert.Equal(permitted.Id, (await subject.GetAsync(permitted.Id, CancellationToken.None))!.Id);
        Assert.Equal(permitted.Id, (await subject.GetAsync("FND-0001", CancellationToken.None))!.Id);
        Assert.Null(await subject.GetAsync(hidden.Id, CancellationToken.None));
        Assert.Null(await subject.GetAsync("FND-0002", CancellationToken.None));
        Assert.Equal(hidden.Id, (await all.GetAsync("FND-0002", CancellationToken.None))!.Id);
        Assert.Equal(2, (await all.QueryAsync(null, CancellationToken.None)).Count);
    }

    [Theory]
    [InlineData("hidden")]
    [InlineData("replay")]
    [InlineData("unregistered")]
    public async Task Findings_LimitedHost_RejectsRegistrationOutsidePermittedWorkspaces(string target)
    {
        using var directory = new TemporaryDirectory();
        Arrangement arranged = await ArrangeAsync(directory);
        await using ServiceProvider open = Compose(arranged.Path, WorkspaceAccess.Unrestricted);
        await using ServiceProvider limited = Compose(arranged.Path, WorkspaceAccess.Only(arranged.Permitted));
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

        await Assert.ThrowsAsync<ReviewValidationException>(() => subject.RegisterAsync(request, CancellationToken.None).AsTask());

        Assert.Single(await all.QueryAsync(null, CancellationToken.None));
        Assert.Equal("permitted", (await subject.RegisterAsync(Request("permitted", arranged.PermittedRepository), CancellationToken.None)).OperationKey);
    }

    // SECURITY.md names this exception: operation keys are unique across the database, so the caller learns that one is in use.
    [Fact]
    public async Task Findings_LimitedHost_OperationKeyRetainedInAHiddenWorkspace_IsRefusedAsConflict()
    {
        using var directory = new TemporaryDirectory();
        Arrangement arranged = await ArrangeAsync(directory);
        await using ServiceProvider open = Compose(arranged.Path, WorkspaceAccess.Unrestricted);
        await using ServiceProvider limited = Compose(arranged.Path, WorkspaceAccess.Only(arranged.Permitted));
        var all = new FindingService(open.GetRequiredService<IFindingStorageService>(), open.GetRequiredService<IWorkspaceCatalogQueryService>(), TimeProvider.System);
        FindingResponse hidden = await all.RegisterAsync(Request("taken", arranged.HiddenRepository), CancellationToken.None);
        var subject = new FindingService(limited.GetRequiredService<IFindingStorageService>(), limited.GetRequiredService<IWorkspaceCatalogQueryService>(), TimeProvider.System);

        await Assert.ThrowsAsync<ReviewConflictException>(() => subject.RegisterAsync(Request("taken", arranged.PermittedRepository), CancellationToken.None).AsTask());

        Assert.Empty(await subject.QueryAsync(null, CancellationToken.None));
        Assert.Equal(hidden.Id, Assert.Single(await all.QueryAsync(null, CancellationToken.None)).Id);
        Assert.Equal("free", (await subject.RegisterAsync(Request("free", arranged.PermittedRepository), CancellationToken.None)).OperationKey);
    }

    [Fact]
    public async Task Flags_LimitedHost_ReadsOnlyInPermittedWorkspaces()
    {
        using var directory = new TemporaryDirectory();
        Arrangement arranged = await ArrangeAsync(directory);
        await using ServiceProvider open = Compose(arranged.Path, WorkspaceAccess.Unrestricted);
        await using ServiceProvider limited = Compose(arranged.Path, WorkspaceAccess.Only(arranged.Permitted));
        await Flags(open).RegisterAsync(FlagRequest("permitted", arranged.Permitted, arranged.PermittedRepository), CancellationToken.None);
        await Flags(open).RegisterAsync(FlagRequest("hidden", arranged.Hidden, arranged.HiddenRepository), CancellationToken.None);
        IReviewQueryService subject = limited.GetRequiredService<IReviewQueryService>();

        Assert.Equal("permitted", Assert.Single((await subject.ReadAsync(new ReviewQuery(arranged.Permitted), CancellationToken.None)).Flags.Items).Id);
        Assert.Empty((await subject.ReadAsync(new ReviewQuery(arranged.Hidden), CancellationToken.None)).Flags.Items);
        Assert.NotNull(await subject.FindFlagAsync(arranged.Permitted, "permitted", CancellationToken.None));
        Assert.Null(await subject.FindFlagAsync(arranged.Permitted, "hidden", CancellationToken.None));
        Assert.Null(await subject.FindFlagAsync(arranged.Hidden, "hidden", CancellationToken.None));
        Assert.NotNull(await open.GetRequiredService<IReviewQueryService>().FindFlagAsync(arranged.Hidden, "hidden", CancellationToken.None));
    }

    [Fact]
    public async Task Flags_LimitedHost_RegistersRevisesAndDecidesOnlyInPermittedWorkspaces()
    {
        using var directory = new TemporaryDirectory();
        Arrangement arranged = await ArrangeAsync(directory);
        await using ServiceProvider open = Compose(arranged.Path, WorkspaceAccess.Unrestricted);
        await using ServiceProvider limited = Compose(arranged.Path, WorkspaceAccess.Only(arranged.Permitted));
        RegisterFlag retained = FlagRequest("retained", arranged.Hidden, arranged.HiddenRepository);
        RegisteredFlag hidden = await Flags(open).RegisterAsync(retained, CancellationToken.None);
        FlagRegistrationService subject = Flags(limited);
        var decisions = new FlagDecisionService(limited.GetRequiredService<IFlagDecisionStorageService>(), TimeProvider.System);

        await Assert.ThrowsAsync<ReviewValidationException>(() => subject.RegisterAsync(FlagRequest("new", arranged.Hidden, arranged.HiddenRepository), CancellationToken.None));
        // A hidden Flag gets the answer of a Flag that does not exist, whichever workspace the caller names.
        await Assert.ThrowsAsync<FlagNotFoundException>(() => subject.ReviseAsync(FlagRevision("retained", arranged.Permitted), CancellationToken.None));
        await Assert.ThrowsAsync<FlagNotFoundException>(() => subject.ReviseAsync(FlagRevision("retained", arranged.Hidden), CancellationToken.None));
        await Assert.ThrowsAsync<FlagNotFoundException>(() => subject.ReviseAsync(FlagRevision("absent", arranged.Permitted), CancellationToken.None));
        await Assert.ThrowsAsync<FlagNotFoundException>(() => decisions.DecideAsync(Dismissal("retained", arranged.Permitted, hidden.RevisionId), CancellationToken.None));
        await Assert.ThrowsAsync<FlagNotFoundException>(() => decisions.DecideAsync(Dismissal("retained", arranged.Hidden, hidden.RevisionId), CancellationToken.None));
        await Assert.ThrowsAsync<FlagNotFoundException>(() => decisions.DecideAsync(Dismissal("absent", arranged.Permitted, hidden.RevisionId), CancellationToken.None));

        Assert.Equal(hidden, await Flags(open).RegisterAsync(retained, CancellationToken.None));
        RegisteredFlag own = await subject.RegisterAsync(FlagRequest("own", arranged.Permitted, arranged.PermittedRepository), CancellationToken.None);
        RegisteredFlag revised = await subject.ReviseAsync(FlagRevision("own", arranged.Permitted), CancellationToken.None);
        Assert.NotEqual(own.RevisionId, revised.RevisionId);
        Assert.Equal(FlagVerdict.Dismissed, (await decisions.DecideAsync(Dismissal("own", arranged.Permitted, revised.RevisionId), CancellationToken.None)).Verdict);
    }

    // SECURITY.md names this exception: Flag IDs are unique across the database, so the caller learns that one is in use.
    [Fact]
    public async Task Flags_LimitedHost_IdentityRetainedInAHiddenWorkspace_IsRefusedAsConflict()
    {
        using var directory = new TemporaryDirectory();
        Arrangement arranged = await ArrangeAsync(directory);
        await using ServiceProvider open = Compose(arranged.Path, WorkspaceAccess.Unrestricted);
        await using ServiceProvider limited = Compose(arranged.Path, WorkspaceAccess.Only(arranged.Permitted));
        RegisterFlag retained = FlagRequest("taken", arranged.Hidden, arranged.HiddenRepository);
        RegisteredFlag hidden = await Flags(open).RegisterAsync(retained, CancellationToken.None);
        FlagRegistrationService subject = Flags(limited);

        await Assert.ThrowsAsync<ReviewConflictException>(() => subject.RegisterAsync(FlagRequest("taken", arranged.Permitted, arranged.PermittedRepository), CancellationToken.None));

        Assert.Equal(hidden, await Flags(open).RegisterAsync(retained, CancellationToken.None));
        Assert.Equal("free", (await subject.RegisterAsync(FlagRequest("free", arranged.Permitted, arranged.PermittedRepository), CancellationToken.None)).Id);
    }

    [Fact]
    public async Task Index_LimitedHost_ListsAndReadsOnlyPermittedWorkspaces()
    {
        using var directory = new TemporaryDirectory();
        Arrangement arranged = await ArrangeAsync(directory);
        IndexTestApplication open = OpenIndex(arranged.Path, WorkspaceAccess.Unrestricted);
        string permittedDocument = Upload(open, arranged.Permitted, "Permitted.md");
        string hiddenDocument = Upload(open, arranged.Hidden, "Hidden.md");
        IndexTestApplication subject = OpenIndex(arranged.Path, WorkspaceAccess.Only(arranged.Permitted));

        IndexCatalog catalog = subject.Catalogs.Catalog();

        Assert.Equal(arranged.Permitted, Assert.Single(catalog.Workspaces).Id);
        Assert.Equal(arranged.Permitted, Assert.Single(catalog.Indexes).WorkspaceId);
        Assert.Equal(arranged.Permitted, Assert.Single(catalog.Folders).WorkspaceId);
        Assert.Equal(permittedDocument, Assert.Single(catalog.Documents).Id);
        Assert.Equal("# Permitted.md\n", subject.Documents.ReadMarkdown(arranged.Permitted, "research", permittedDocument));
        Assert.Throws<ArgumentException>(() => subject.Documents.ReadMarkdown(arranged.Hidden, "research", hiddenDocument));
        Assert.Throws<ArgumentException>(() => subject.Catalogs.CreateIndex(arranged.Hidden, "other", "Other", "", CancellationToken.None));
        Assert.Throws<ArgumentException>(() => subject.Dossiers.ListDossiers(arranged.Hidden, "research"));
        Assert.Equal(2, open.Catalogs.Catalog().Documents.Count);
    }

    [Fact]
    public async Task IndexSummaries_LimitedHost_RejectsRequestHandlesForHiddenWorkspaces()
    {
        using var directory = new TemporaryDirectory();
        Arrangement arranged = await ArrangeAsync(directory);
        IndexTestApplication open = OpenIndex(arranged.Path, WorkspaceAccess.Unrestricted);
        Guid permitted = open.Summaries.RequestSummary(arranged.Permitted, "research", Upload(open, arranged.Permitted, "Permitted.md"), false).RequestId;
        Guid hidden = open.Summaries.RequestSummary(arranged.Hidden, "research", Upload(open, arranged.Hidden, "Hidden.md"), false).RequestId;
        IndexTestApplication subject = OpenIndex(arranged.Path, WorkspaceAccess.Only(arranged.Permitted));

        Assert.Equal("# Permitted.md\n", subject.Summaries.ReadSummary(permitted));
        Assert.Throws<ArgumentException>(() => subject.Summaries.ReadSummary(hidden));
        Assert.Throws<ArgumentException>(() => subject.Summaries.SummaryStatus(hidden));
        Assert.Throws<ArgumentException>(() => subject.Summaries.SaveSummary(hidden, ["Written by a limited host."], null));
        Assert.False(open.Summaries.SummaryStatus(hidden).Completed);
        Assert.Equal("# Hidden.md\n", open.Summaries.ReadSummary(hidden));
    }

    [Fact]
    public async Task ProviderConnections_LimitedHost_ListsFindsAndRegistersOnlyForPermittedWorkspaces()
    {
        using var directory = new TemporaryDirectory();
        Arrangement arranged = await ArrangeAsync(directory);
        await using ServiceProvider open = Compose(arranged.Path, WorkspaceAccess.Unrestricted);
        await using ServiceProvider limited = Compose(arranged.Path, WorkspaceAccess.Only(arranged.Permitted));
        IWorkspaceProviderConnections all = open.GetRequiredService<IWorkspaceProviderConnections>();
        WorkspaceProviderConnection retained = all.Register(arranged.Hidden, "GitHub", new Uri("https://github.com"), default)!;
        IWorkspaceProviderConnections subject = limited.GetRequiredService<IWorkspaceProviderConnections>();

        Assert.Empty(subject.List(arranged.Hidden, default));
        Assert.Null(subject.Find(arranged.Hidden, retained.Id, default));
        Assert.Null(subject.Register(arranged.Hidden, "AzureDevOps", new Uri("https://dev.azure.com/acme"), default));
        Assert.Equal(retained.Id, Assert.Single(all.List(arranged.Hidden, default)).Id);

        // A connection belongs to the organization, so a permitted workspace of that organization sees it under its own ID.
        Assert.Equal(retained with { WorkspaceId = arranged.Permitted }, Assert.Single(subject.List(arranged.Permitted, default)));
        Assert.Equal(arranged.Permitted, subject.Find(arranged.Permitted, retained.Id, default)!.WorkspaceId);
        Assert.Equal(retained.Id, subject.Register(arranged.Permitted, "GitHub", new Uri("https://github.com"), default)!.Id);
    }

    [Fact]
    public async Task HostedCheckouts_LimitedHost_ReadsAndBindsOnlyInPermittedWorkspaces()
    {
        using var directory = new TemporaryDirectory();
        Arrangement arranged = await ArrangeAsync(directory);
        await using ServiceProvider open = Compose(arranged.Path, WorkspaceAccess.Unrestricted);
        await using ServiceProvider limited = Compose(arranged.Path, WorkspaceAccess.Only(arranged.Permitted));
        Guid connection = open.GetRequiredService<IWorkspaceProviderConnections>()
            .Register(arranged.Hidden, "GitHub", new Uri("https://github.com"), default)!.Id;
        var observed = new HostedRemoteIdentity(new("github", "https://github.com/acme", "42"), "acme/billing", new Uri("https://github.com/acme/billing.git"));
        IWorkspaceHostedRemoteStore subject = limited.GetRequiredService<IWorkspaceHostedRemoteStore>();

        Assert.Null(subject.ReadCheckout(arranged.Hidden, arranged.HiddenRepository, default));
        IWorkspaceHostedRemoteStore unrestricted = open.GetRequiredService<IWorkspaceHostedRemoteStore>();
        HostedCheckoutSnapshot hidden = Assert.IsType<HostedCheckoutSnapshot>(
            unrestricted.ReadCheckout(arranged.Hidden, arranged.HiddenRepository, default));
        Assert.Equal("C:/checkouts/hidden", hidden.Path);
        Assert.Equal(HostedBindOutcome.Rejected, subject.TryBind(arranged.Hidden, arranged.HiddenRepository, hidden, connection, observed, default));
        IWorkspaceCatalogQueryService catalog = open.GetRequiredService<IWorkspaceCatalogQueryService>();
        Assert.Empty(catalog.FindRepository(arranged.HiddenRepository)!.HostedRepositories);

        HostedCheckoutSnapshot permitted = Assert.IsType<HostedCheckoutSnapshot>(
            subject.ReadCheckout(arranged.Permitted, arranged.PermittedRepository, default));
        Assert.Equal("C:/checkouts/permitted", permitted.Path);
        Assert.Equal(HostedBindOutcome.Changed, subject.TryBind(arranged.Permitted, arranged.HiddenRepository, hidden, connection, observed, default));
        Assert.Equal(HostedBindOutcome.Bound, subject.TryBind(arranged.Permitted, arranged.PermittedRepository, permitted, connection, observed, default));
        HostedCheckoutSnapshot pinned = Assert.IsType<HostedCheckoutSnapshot>(
            subject.ReadCheckout(arranged.Permitted, arranged.PermittedRepository, default));
        HostedRemoteIdentity transferred = observed with
        {
            Identity = observed.Identity with { Organization = "https://github.com/new-owner" },
            Locator = "new-owner/billing",
            CloneUrl = new Uri("https://github.com/new-owner/billing.git")
        };
        Assert.Equal(HostedBindOutcome.Bound, subject.TryBind(arranged.Permitted, arranged.PermittedRepository, pinned, connection, transferred, default));
        Assert.Equal(HostedBindOutcome.Changed, subject.TryBind(arranged.Permitted, arranged.PermittedRepository, pinned, connection, observed, default));
        Assert.Equal(transferred.Identity, Assert.Single(catalog.FindRepository(arranged.PermittedRepository)!.HostedRepositories).Identity);
        Assert.Empty(catalog.FindRepository(arranged.HiddenRepository)!.HostedRepositories);
    }

    [Fact]
    public async Task Designer_LimitedHost_ReadsAndWritesOnlyInPermittedWorkspacesWithoutContactingAProvider()
    {
        using var directory = new TemporaryDirectory();
        Arrangement arranged = await ArrangeAsync(directory);
        await using ServiceProvider open = ComposeDesigner(arranged.Path, WorkspaceAccess.Unrestricted);
        await using ServiceProvider limited = ComposeDesigner(arranged.Path, WorkspaceAccess.Only(arranged.Permitted));
        var input = new DomainInput("Pricing", "Prices energy contracts.", null, null, null, "Draft");
        var narrative = new ScenarioNarrative("Sell energy", new([], []), new("Sales", "A request arrives", [], []), [], [], [], "");
        string hidden = open.GetRequiredService<IDesignerDefinitions>().SaveDomain(arranged.Hidden, null, input, default).Id;
        open.GetRequiredService<IDesignerProcesses>().SaveScenario(new(arranged.Hidden, hidden, "sell", "Sell", narrative), default);
        Guid connection = open.GetRequiredService<IDesignerSources>()
            .RegisterProvider(new(arranged.Hidden, "github", new Uri("https://github.com")), default).Id;
        IDesignerDefinitions definitions = limited.GetRequiredService<IDesignerDefinitions>();
        IDesignerProcesses processes = limited.GetRequiredService<IDesignerProcesses>();
        IDesignerSources sources = limited.GetRequiredService<IDesignerSources>();
        IDesignerEvidence evidence = limited.GetRequiredService<IDesignerEvidence>();
        IDesignerTraces traces = limited.GetRequiredService<IDesignerTraces>();
        IDesignerWorkItems workItems = limited.GetRequiredService<IDesignerWorkItems>();

        // Every answer for a hidden workspace is the answer for a workspace that does not exist.
        Assert.Throws<DesignerNotFoundException>(() => definitions.ListDomains(arranged.Hidden, default));
        Assert.Throws<DesignerNotFoundException>(() => definitions.ReadDomain(arranged.Hidden, hidden, default));
        Assert.Throws<DesignerNotFoundException>(() => definitions.SaveDomain(arranged.Hidden, null, input, default));
        Assert.Throws<DesignerNotFoundException>(() => definitions.SaveDomain(arranged.Hidden, hidden, input with { ExpectedVersion = 0 }, default));
        Assert.Throws<DesignerNotFoundException>(() => processes.ListScenarios(arranged.Hidden, hidden, default));
        Assert.Throws<DesignerNotFoundException>(() => processes.SaveScenario(new(arranged.Hidden, hidden, "sell", "Changed", narrative, 0), default));
        Assert.Throws<DesignerNotFoundException>(() => processes.ListFlows(arranged.Hidden, hidden, default));
        Assert.Throws<DesignerNotFoundException>(() => limited.GetRequiredService<IDesignerRequirements>().ListRequirements(arranged.Hidden, default));
        Assert.Throws<DesignerNotFoundException>(() => sources.ListProviders(arranged.Hidden, default));
        Assert.Throws<DesignerNotFoundException>(() => sources.RegisterProvider(new(arranged.Hidden, "github", new Uri("https://github.com")), default));
        await Assert.ThrowsAsync<DesignerNotFoundException>(() => sources.RegisterSourceAsync(new(arranged.Hidden, connection, "acme/billing"), default));
        await Assert.ThrowsAsync<DesignerNotFoundException>(() => sources.ListSourcesAsync(arranged.Hidden, default));
        await Assert.ThrowsAsync<DesignerNotFoundException>(() =>
            sources.BindCheckoutAsync(arranged.Hidden, arranged.HiddenRepository, Guid.NewGuid(), default));
        await Assert.ThrowsAsync<DesignerNotFoundException>(() => evidence.ReadUpdateAsync(arranged.Hidden, Guid.NewGuid(), default));
        await Assert.ThrowsAsync<DesignerNotFoundException>(() => traces.ReadScenarioTraceAsync(arranged.Hidden, hidden, "sell", default));
        await Assert.ThrowsAsync<DesignerNotFoundException>(() => traces.ReadRequirementAsync(arranged.Hidden, "REQ-01", default));
        await Assert.ThrowsAsync<DesignerNotFoundException>(() => workItems.ReadScenarioAsync(arranged.Hidden, hidden, "sell", default));
        await Assert.ThrowsAsync<DesignerNotFoundException>(() => workItems.LinkScenarioAsync(arranged.Hidden, hidden, "sell", connection, "42", default));

        // A hidden domain is not reachable through a permitted workspace either.
        Assert.Throws<DesignerNotFoundException>(() => definitions.ReadDomain(arranged.Permitted, hidden, default));
        Assert.Throws<DesignerNotFoundException>(() => processes.ListScenarios(arranged.Permitted, hidden, default));
        Assert.Throws<DesignerNotFoundException>(() => processes.SaveScenario(new(arranged.Permitted, hidden, "new", "New", narrative), default));

        Assert.Equal("Sell", Assert.Single(open.GetRequiredService<IDesignerProcesses>().ListScenarios(arranged.Hidden, hidden, default)).Title);
        Assert.Equal(0, open.GetRequiredService<IDesignerDefinitions>().ReadDomain(arranged.Hidden, hidden, default).Domain.Version);
        string permitted = definitions.SaveDomain(arranged.Permitted, null, input, default).Id;
        Assert.Equal(permitted, Assert.Single(definitions.ListDomains(arranged.Permitted, default)).Id);
        Assert.Empty(processes.ListScenarios(arranged.Permitted, permitted, default));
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

    private static string Upload(IndexTestApplication index, Guid workspace, string fileName)
    {
        index.Catalogs.CreateIndex(workspace, "research", "Research", "", CancellationToken.None);
        Guid folder = index.Catalogs.CreateFolder(workspace, "research", "Sources").Id;
        string content = Convert.ToBase64String(Encoding.UTF8.GetBytes("# " + fileName + "\n"));
        return index.Documents.Upload(new(Guid.NewGuid(), new(workspace, "research"), folder, fileName, content, null, null),
            CancellationToken.None).Receipt.DocumentId;
    }

    private static ServiceProvider Compose(string path, WorkspaceAccess access)
    {
        var services = new ServiceCollection();
        services.AddWorkspacePersistence(path, access);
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
        DesignerModule.ConfigureServices(services, path);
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
        await EpicDatabaseMigrator.ApplyAsync(path);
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
            db.InsertRepository(repository.ToString("D"), organization, "Local");
            db.InsertCheckout(repository.ToString("D"), workspace.ToString("D"), organization, name, name.ToUpperInvariant(), "C:/checkouts/" + name);
        }

        return arranged;
    }

    private sealed record Arrangement(string Path, Guid Permitted, Guid Hidden, Guid PermittedRepository, Guid HiddenRepository);
}
