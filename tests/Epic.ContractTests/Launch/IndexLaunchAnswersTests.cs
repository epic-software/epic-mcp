using System.Text.Json;
using Epic.Database.Migrations;
using Epic.Index;
using Epic.Infra.Sqlite;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Mcp.Launch;
using Epic.Modules.Index.Composition;
using Epic.Testing;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.Launch;

/// <summary>
/// Verifies what the Index module answers for the dashboard of its view on a standalone installation: the catalog and
/// the dossier list of each index of the shown workspace, each as the tool gives it and with the arguments the view sends.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class IndexLaunchAnswersTests : IDisposable
{
    private static readonly Guid s_second = new("10000000-0000-0000-0000-000000000020");

    private readonly TemporaryDirectory _directory = new();

    private string Database => Path.Combine(_directory.Path, "epic.db");

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// The view of a standalone installation names no storage in its calls, so the answers name none either: the
    /// catalog without arguments, then the dossier list of each index by its workspace and key.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    [EpicRequirement("index-module")]
    public async Task ReadAsync_StandaloneWithTwoIndexes_AnswersTheCatalogAndEachDossierListWithoutAStorage(CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication application = await ApplicationAsync(cancellationToken);
        IndexTestApplication.IndexToolCalls tools = application.Tools(new CapabilityAuthorization(null));
        tools.Call("index_create", new { workspaceId = CatalogSeed.Workspace, shortKey = "alpha", title = "Alpha" }, cancellationToken);
        tools.Call("index_create", new { workspaceId = CatalogSeed.Workspace, shortKey = "beta", title = "Beta" }, cancellationToken);

        // Act
        IReadOnlyList<AppLaunchAnswer> actual = await ReadAsync(application, new CapabilityAuthorization(null), CatalogSeed.Workspace, cancellationToken);

        // Assert
        await Assert.That(Requests(actual)).IsEqualTo(string.Join('\n',
            "index_catalog {} ok",
            $$"""index_dossier_list {"workspaceId":"{{CatalogSeed.Workspace:D}}","shortKey":"alpha"} ok""",
            $$"""index_dossier_list {"workspaceId":"{{CatalogSeed.Workspace:D}}","shortKey":"beta"} ok"""));
    }

    /// <summary>
    /// An answer is the result of the tool for the same arguments, so the view reads it as it reads its own call.
    /// </summary>
    /// <param name="tool">The tool of the answer.</param>
    /// <param name="arguments">The arguments of the view's call, as JSON.</param>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    [EpicRequirement("index-module")]
    [Arguments("index_catalog", "{}")]
    [Arguments("index_dossier_list", """{"workspaceId":"10000000-0000-0000-0000-000000000010","shortKey":"alpha"}""")]
    public async Task ReadAsync_IndexWithADossier_GivesEachAnswerAsItsToolGivesIt(string tool, string arguments, CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication application = await ApplicationAsync(cancellationToken);
        IndexTestApplication.IndexToolCalls tools = application.Tools(new CapabilityAuthorization(null));
        tools.Call("index_create", new { workspaceId = CatalogSeed.Workspace, shortKey = "alpha", title = "Alpha" }, cancellationToken);
        tools.Call("index_dossier_save", new { workspaceId = CatalogSeed.Workspace, shortKey = "alpha", draft = Draft() }, cancellationToken);
        string expected = tools.Call(tool, JsonSerializer.Deserialize<JsonElement>(arguments), cancellationToken).StructuredContent!.Value.GetRawText();

        // Act
        IReadOnlyList<AppLaunchAnswer> actual = await ReadAsync(application, new CapabilityAuthorization(null), CatalogSeed.Workspace, cancellationToken);

        // Assert
        await Assert.That(actual.Single(answer => answer.Tool == tool).Result.StructuredContent!.Value.GetRawText()).IsEqualTo(expected);
    }

    /// <summary>
    /// The dossier list of an answer is the list of the index that its arguments name.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    [EpicRequirement("index-module")]
    public async Task ReadAsync_IndexWithADossier_ListsThatDossierInTheAnswerOfItsIndex(CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication application = await ApplicationAsync(cancellationToken);
        IndexTestApplication.IndexToolCalls tools = application.Tools(new CapabilityAuthorization(null));
        tools.Call("index_create", new { workspaceId = CatalogSeed.Workspace, shortKey = "alpha", title = "Alpha" }, cancellationToken);
        tools.Call("index_dossier_save", new { workspaceId = CatalogSeed.Workspace, shortKey = "alpha", draft = Draft() }, cancellationToken);

        // Act
        IReadOnlyList<AppLaunchAnswer> actual = await ReadAsync(application, new CapabilityAuthorization(null), CatalogSeed.Workspace, cancellationToken);

        // Assert
        JsonElement listed = actual.Single(answer => answer.Tool == "index_dossier_list").Result.StructuredContent!.Value;
        await Assert.That(string.Join(',', listed.GetProperty("dossiers").EnumerateArray().Select(dossier => dossier.GetProperty("title").GetString())))
            .IsEqualTo("Gateway");
    }

    /// <summary>
    /// The dashboard shows one workspace, so only the lists of that workspace are read: the one the launch selected.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    [EpicRequirement("index-module")]
    public async Task ReadAsync_SelectedWorkspaceOfTwo_ReadsTheDossierListsOfThatWorkspaceOnly(CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication application = await ApplicationAsync(cancellationToken);
        await AddSecondWorkspaceAsync(application, cancellationToken);

        // Act
        IReadOnlyList<AppLaunchAnswer> actual = await ReadAsync(application, new CapabilityAuthorization(null), s_second, cancellationToken);

        // Assert
        await Assert.That(Requests(actual)).IsEqualTo(string.Join('\n',
            "index_catalog {} ok",
            $$"""index_dossier_list {"workspaceId":"{{s_second:D}}","shortKey":"zeta"} ok"""));
    }

    /// <summary>
    /// Without a selection that the catalog has, the dashboard that shows a workspace shows the first one of the
    /// catalog, so the lists of that one are read.
    /// </summary>
    /// <param name="selected">The workspace the launch selected, or null when it selected none.</param>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    [EpicRequirement("index-module")]
    [Arguments(null)]
    [Arguments("10000000-0000-0000-0000-000000000099")]
    public async Task ReadAsync_NoSelectionInTheCatalog_ReadsTheDossierListsOfTheFirstWorkspace(string? selected, CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication application = await ApplicationAsync(cancellationToken);
        await AddSecondWorkspaceAsync(application, cancellationToken);
        Guid? workspaceId = selected is null ? null : Guid.Parse(selected);

        // Act
        IReadOnlyList<AppLaunchAnswer> actual = await ReadAsync(application, new CapabilityAuthorization(null), workspaceId, cancellationToken);

        // Assert
        await Assert.That(Requests(actual)).IsEqualTo(string.Join('\n',
            "index_catalog {} ok",
            $$"""index_dossier_list {"workspaceId":"{{CatalogSeed.Workspace:D}}","shortKey":"alpha"} ok"""));
    }

    /// <summary>
    /// A caller who may not read the indexes gets the refusal of the catalog as its answer, and no list is read after it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    [EpicRequirement("index-module")]
    public async Task ReadAsync_CallerWhoMayNotRead_AnswersTheCatalogWithItsRefusalAndReadsNoList(CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication application = await ApplicationAsync(cancellationToken);
        application.Tools(new CapabilityAuthorization(null))
            .Call("index_create", new { workspaceId = CatalogSeed.Workspace, shortKey = "alpha", title = "Alpha" }, cancellationToken);

        // Act
        IReadOnlyList<AppLaunchAnswer> actual = await ReadAsync(application, new CapabilityAuthorization(CapabilityAuthorization.DenyAll),
            CatalogSeed.Workspace, cancellationToken);

        // Assert
        await Assert.That(Requests(actual)).IsEqualTo("index_catalog {} failed");
    }

    /// <summary>
    /// A list that fails for a reason of its own says nothing about the other indexes, so the next list is read, as
    /// the view reads it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    [EpicRequirement("index-module")]
    public async Task ReadAsync_OneDossierListFails_ReadsTheListsAfterIt(CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication application = await ApplicationAsync(cancellationToken);
        IndexTestApplication.IndexToolCalls tools = application.Tools(new CapabilityAuthorization(null));
        tools.Call("index_create", new { workspaceId = CatalogSeed.Workspace, shortKey = "alpha", title = "Alpha" }, cancellationToken);
        tools.Call("index_create", new { workspaceId = CatalogSeed.Workspace, shortKey = "beta", title = "Beta" }, cancellationToken);
        tools.Call("index_create", new { workspaceId = CatalogSeed.Workspace, shortKey = "gamma", title = "Gamma" }, cancellationToken);

        // Act
        IReadOnlyList<AppLaunchAnswer> actual = await ReadAsync(application, new RefusesTheSecondRead(), CatalogSeed.Workspace, cancellationToken);

        // Assert
        await Assert.That(Requests(actual)).IsEqualTo(string.Join('\n',
            "index_catalog {} ok",
            $$"""index_dossier_list {"workspaceId":"{{CatalogSeed.Workspace:D}}","shortKey":"alpha"} failed""",
            $$"""index_dossier_list {"workspaceId":"{{CatalogSeed.Workspace:D}}","shortKey":"beta"} ok""",
            $$"""index_dossier_list {"workspaceId":"{{CatalogSeed.Workspace:D}}","shortKey":"gamma"} ok"""));
    }

    /// <summary>
    /// The launch waits for the lists, so at most 12 are read, however many indexes the workspace has: those of the
    /// first 12 indexes of the catalog.
    /// </summary>
    /// <param name="cancellationToken">Cancels the reads when the test run stops.</param>
    [Test]
    [EpicRequirement("index-module")]
    public async Task ReadAsync_WorkspaceWithThirteenIndexes_ReadsTheDossierListsOfTheFirstTwelve(CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication application = await ApplicationAsync(cancellationToken);
        IndexTestApplication.IndexToolCalls tools = application.Tools(new CapabilityAuthorization(null));
        foreach (int number in Enumerable.Range(0, 13))
        {
            tools.Call("index_create", new { workspaceId = CatalogSeed.Workspace, shortKey = $"index-{number:D2}", title = $"Index {number:D2}" }, cancellationToken);
        }

        // Act
        IReadOnlyList<AppLaunchAnswer> actual = await ReadAsync(application, new CapabilityAuthorization(null), CatalogSeed.Workspace, cancellationToken);

        // Assert
        await Assert.That(string.Join(',', actual.Skip(1).Select(answer => answer.Arguments["shortKey"]!.GetValue<string>()))).IsEqualTo(
            "index-00,index-01,index-02,index-03,index-04,index-05,index-06,index-07,index-08,index-09,index-10,index-11");
    }

    /// <summary>
    /// The source answers for the Index view, which is how the tool that opens the app finds it.
    /// </summary>
    /// <param name="cancellationToken">Cancels the composition when the test run stops.</param>
    [Test]
    [EpicRequirement("index-module")]
    public async Task View_IsTheIndexView(CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication application = await ApplicationAsync(cancellationToken);
        await using ServiceProvider services = Compose(application, new CapabilityAuthorization(null));

        // Act
        string actual = services.GetServices<IAppLaunchAnswers>().Single().View;

        // Assert
        await Assert.That(actual).IsEqualTo("index");
    }

    private async Task<IndexTestApplication> ApplicationAsync(CancellationToken cancellationToken)
    {
        await TestDatabase.CreateAsync(Database, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(Database, cancellationToken: cancellationToken);
        return new(new IndexTestStore(Database, new SqliteWorkspaceCatalogQueryService(Database)));
    }

    // A second workspace after the fixture one in the catalog, and one index in each.
    private async Task AddSecondWorkspaceAsync(IndexTestApplication application, CancellationToken cancellationToken)
    {
        await using (EpicDbContext db = EpicDbContextFactory.Create(Database))
        {
            db.InsertWorkspace(s_second.ToString("D"), WorkspaceCatalogScope.OrganizationId.ToString("D"), "second-workspace", "Second workspace");
        }

        IndexTestApplication.IndexToolCalls tools = application.Tools(new CapabilityAuthorization(null));
        tools.Call("index_create", new { workspaceId = CatalogSeed.Workspace, shortKey = "alpha", title = "Alpha" }, cancellationToken);
        tools.Call("index_create", new { workspaceId = s_second, shortKey = "zeta", title = "Zeta" }, cancellationToken);
    }

    // The registered source of the module, over the application services of the test, as a host composes it.
    private static async Task<IReadOnlyList<AppLaunchAnswer>> ReadAsync(IndexTestApplication application, ICapabilityAuthorization authorization,
        Guid? workspaceId, CancellationToken cancellationToken)
    {
        await using ServiceProvider services = Compose(application, authorization);
        return await services.GetServices<IAppLaunchAnswers>().Single().ReadAsync(workspaceId, cancellationToken).ToListAsync(cancellationToken);
    }

    private static ServiceProvider Compose(IndexTestApplication application, ICapabilityAuthorization authorization)
    {
        var registrations = new ServiceCollection();
        registrations.AddLogging();
        LocalIndexModule.Create(NoDatabase.Path).ConfigureMcp(registrations.AddMcpServer());
        registrations.AddSingleton<IIndexCatalogs>(application.Catalogs);
        registrations.AddSingleton<IIndexAccess>(application.Catalogs);
        registrations.AddSingleton<IIndexDocuments>(application.Documents);
        registrations.AddSingleton<IIndexDossiers>(application.Dossiers);
        registrations.AddSingleton(authorization);
        return registrations.BuildServiceProvider();
    }

    // The tool, the arguments and the outcome of each answer, one answer to a line and in the order of the answers.
    private static string Requests(IReadOnlyList<AppLaunchAnswer> answers) => string.Join('\n', answers.Select(answer =>
        $"{answer.Tool} {answer.Arguments.ToJsonString()} {(answer.Result.IsError == true ? "failed" : "ok")}"));

    // A dossier with one page and nothing else.
    private static DossierDraft Draft() => new(Guid.NewGuid(), Guid.NewGuid(), null, "Gateway", "", "Summary",
        new DossierPageDraft(Guid.NewGuid(), "Main", "Main body", []), [], [], []);

    // Allows every action and refuses the second read that is demanded, as a read that fails for a reason of its own.
    private sealed class RefusesTheSecondRead : ICapabilityAuthorization
    {
        private readonly CapabilityAuthorization _nothing = new(CapabilityAuthorization.DenyAll);
        private int _demands;

        public bool Allows(string action) => true;

        public void Demand(string action)
        {
            if (Interlocked.Increment(ref _demands) == 2)
            {
                _nothing.Demand(action);
            }
        }
    }
}
