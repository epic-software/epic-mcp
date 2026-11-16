using System.Text;
using Epic.Database.Migrations;
using Epic.Index;
using Epic.Index.Data.Sql;
using Epic.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Findings;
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

    private static RegisterFindingRequest Request(string name, Guid repository) =>
        new(name, "FindingResponse " + name, "Description " + name, "owner", "repo", "revision-" + name, 1, "High", "", repository);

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
