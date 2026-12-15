using Epic.Index;
using Epic.Mcp.Launch;
using Epic.Testing;
using Epic.Workspace.Data.Sql;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Verifies what the Index module of a connected installation answers for the dashboards of its view: the indexes of
/// the host and the indexes on this PC, each answer with the storage that the call of the view names.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class ConnectedIndexLaunchAnswersTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();

    private string Database => Path.Combine(_directory.Path, "epic.db");

    private string LocalDatabase => Path.Combine(_directory.Path, "local.db");

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// The view has a dashboard for each storage, and each of its calls names the storage: the answers of the host
    /// come first, then those of this PC.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("index-module")]
    public async Task ReadAsync_HostThatOffersDossiers_NamesTheStorageInEachAnswerHostFirst(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedIndexServer server = await ServerAsync(IndexContractOperations.All, cancellationToken);
        Guid workspaceId = CatalogSeed.Workspace;
        await server.CallAsync("index_create", new { workspaceId, shortKey = "alpha", title = "Alpha", storage = "connected" }, cancellationToken);
        await server.CallAsync("index_create", new { workspaceId, shortKey = "own", title = "Own", storage = "local" }, cancellationToken);

        // Act
        IReadOnlyList<AppLaunchAnswer> actual = await ReadAsync(server, cancellationToken);

        // Assert
        await Assert.That(Requests(actual)).IsEqualTo(string.Join('\n',
            """index_catalog {"storage":"connected"} ok""",
            $$"""index_dossier_list {"workspaceId":"{{workspaceId:D}}","shortKey":"alpha","storage":"connected"} ok""",
            """index_catalog {"storage":"local"} ok""",
            $$"""index_dossier_list {"workspaceId":"{{workspaceId:D}}","shortKey":"own","storage":"local"} ok"""));
    }

    /// <summary>
    /// A host that offers no dossiers refuses the first list, and the view asks it for none after that refusal. So no
    /// second list of the host is read, while the lists of this PC are.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("index-module")]
    public async Task ReadAsync_HostThatOffersNoDossiers_ReadsNoListOfTheHostAfterItsRefusal(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedIndexServer server = await ServerAsync(IndexContractOperations.FirstSlice, cancellationToken);
        Guid workspaceId = CatalogSeed.Workspace;
        await server.CallAsync("index_create", new { workspaceId, shortKey = "alpha", title = "Alpha", storage = "connected" }, cancellationToken);
        await server.CallAsync("index_create", new { workspaceId, shortKey = "beta", title = "Beta", storage = "connected" }, cancellationToken);
        await server.CallAsync("index_create", new { workspaceId, shortKey = "own", title = "Own", storage = "local" }, cancellationToken);

        // Act
        IReadOnlyList<AppLaunchAnswer> actual = await ReadAsync(server, cancellationToken);

        // Assert
        await Assert.That(Requests(actual)).IsEqualTo(string.Join('\n',
            """index_catalog {"storage":"connected"} ok""",
            $$"""index_dossier_list {"workspaceId":"{{workspaceId:D}}","shortKey":"alpha","storage":"connected"} failed""",
            """index_catalog {"storage":"local"} ok""",
            $$"""index_dossier_list {"workspaceId":"{{workspaceId:D}}","shortKey":"own","storage":"local"} ok"""));
    }

    /// <summary>
    /// The bound on the dossier lists holds for each storage by itself: the lists of the host take nothing from those
    /// of this PC.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("index-module")]
    public async Task ReadAsync_ThirteenIndexesInEachStorage_ReadsTwelveDossierListsOfEach(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedIndexServer server = await ServerAsync(IndexContractOperations.All, cancellationToken);
        foreach (int number in Enumerable.Range(0, 13))
        {
            var index = new { workspaceId = CatalogSeed.Workspace, shortKey = $"index-{number:D2}", title = $"Index {number:D2}" };
            await server.CallAsync("index_create", new { index.workspaceId, index.shortKey, index.title, storage = "connected" }, cancellationToken);
            await server.CallAsync("index_create", new { index.workspaceId, index.shortKey, index.title, storage = "local" }, cancellationToken);
        }

        // Act
        IReadOnlyList<AppLaunchAnswer> actual = await ReadAsync(server, cancellationToken);

        // Assert
        string[] lists = [.. actual.Where(answer => answer.Tool == "index_dossier_list").Select(answer => answer.Arguments["storage"]!.GetValue<string>())];
        await Assert.That((lists.Count(storage => storage == "connected"), lists.Count(storage => storage == "local"))).IsEqualTo((12, 12));
    }

    /// <summary>
    /// The answer for the indexes of the host is the result of the tool for the connected storage.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("index-module")]
    public async Task ReadAsync_ConnectedCatalog_IsTheResultOfTheToolForTheConnectedStorage(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedIndexServer server = await ServerAsync(IndexContractOperations.All, cancellationToken);
        await server.CallAsync("index_create",
            new { workspaceId = CatalogSeed.Workspace, shortKey = "alpha", title = "Alpha", storage = "connected" }, cancellationToken);
        CallToolResult expected = await server.CallAsync("index_catalog", new { storage = "connected" }, cancellationToken);

        // Act
        IReadOnlyList<AppLaunchAnswer> actual = await ReadAsync(server, cancellationToken);

        // Assert
        await Assert.That(actual[0].Result.StructuredContent!.Value.GetRawText()).IsEqualTo(expected.StructuredContent!.Value.GetRawText());
    }

    // A connected installation: a host that keeps its Index data in a database of its own and states what it offers, and a local database.
    private async Task<ConnectedIndexServer> ServerAsync(IReadOnlyList<string> offered, CancellationToken cancellationToken)
    {
        await TestDatabase.CreateAsync(Database, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(Database, cancellationToken: cancellationToken);
        var hosted = new IndexTestApplication(new IndexTestStore(Database, new SqliteWorkspaceCatalogQueryService(Database)));
        await TestDatabase.CreateAsync(LocalDatabase, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(LocalDatabase, cancellationToken: cancellationToken);
        var host = new ReferenceIndexHost(hosted.Catalogs, hosted.Documents, ConnectedIndex.Token, hosted.Dossiers) { Offered = offered };
        return await ConnectedIndexServer.StartAsync(host, cancellationToken, localDatabase: LocalDatabase);
    }

    // The answers of the module's source for a launch that selected the workspace of the fixture.
    private static async Task<IReadOnlyList<AppLaunchAnswer>> ReadAsync(ConnectedIndexServer server, CancellationToken cancellationToken) =>
        await server.Services.GetServices<IAppLaunchAnswers>().Single().ReadAsync(CatalogSeed.Workspace, cancellationToken).ToListAsync(cancellationToken);

    // The tool, the arguments and the outcome of each answer, one answer to a line and in the order of the answers.
    private static string Requests(IReadOnlyList<AppLaunchAnswer> answers) => string.Join('\n', answers.Select(answer =>
        $"{answer.Tool} {answer.Arguments.ToJsonString()} {(answer.Result.IsError == true ? "failed" : "ok")}"));
}
