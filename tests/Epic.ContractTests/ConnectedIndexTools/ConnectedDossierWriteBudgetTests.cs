using System.Threading.RateLimiting;
using Epic.ContractTests.ConnectedMode;
using Epic.Index;
using Epic.Mcp.Host;
using Epic.Testing;
using Epic.UnitTests;
using Epic.Workspace.Data.Sql;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.ConnectedIndexTools;

/// <summary>
/// Holds a dossier write for the host to the sharing budget. Such a write asks the host first whether it offers the
/// operation, and that question is a request as well: a write whose budget is spent sends nothing at all.
/// </summary>
/// <remarks>
/// The sharing budget is spent by the creation of an index, which asks the host nothing beforehand. So the server does
/// not know yet what the host offers when the dossier write arrives, and the question would be its first.
/// </remarks>
[Property("Boundary", "Contract")]
public sealed class ConnectedDossierWriteBudgetTests : IDisposable
{
    private const string Key = "wire";
    private const string Connected = "connected";
    private static readonly Guid s_dossier = new("10000000-0000-0000-0000-000000000052");
    private static readonly Guid s_revision = new("10000000-0000-0000-0000-000000000053");
    private readonly TemporaryDirectory _directory = new();

    private string Database => Path.Combine(_directory.Path, "epic.db");

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// A dossier write whose sharing budget is spent is refused as throttled, says that nothing was stored, and sends
    /// no request: not the write, and not the question what the host offers. It does not matter whether the host
    /// would have offered the operation.
    /// </summary>
    /// <param name="tool">The name of a dossier tool that writes.</param>
    /// <param name="offered">Whether the host offers the operations on dossiers.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C22")]
    [Arguments("index_dossier_save", true)]
    [Arguments("index_dossier_save", false)]
    [Arguments("index_dossier_upload", true)]
    [Arguments("index_dossier_upload", false)]
    public async Task DossierWrite_WithTheSharingBudgetSpent_IsThrottledAndSendsNothing(string tool, bool offered, CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(offered, cancellationToken);
        using var authorization = new RateLimitedAuthorization(new CapabilityAuthorization(null), Budget(100), Budget(100), sharing: Budget(1));
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken, authorization: authorization);
        CallToolResult created = await server.CallAsync("index_create",
            new { workspaceId = CatalogSeed.Workspace, shortKey = Key, title = "Wire contracts", storage = Connected }, cancellationToken);
        int before = host.Exchanges.Count;

        // Act
        CallToolResult refused = await server.CallAsync(tool, Arguments(tool), cancellationToken);

        // Assert
        await Assert.That(created.IsError is true).IsFalse().Because(ConnectedIndexServer.MessageOf(created));
        (string? kind, _, string? writeOutcome) = ConnectedIndexServer.FailureOf(refused);
        await Assert.That((kind, writeOutcome, host.Exchanges.Count - before)).IsEqualTo(("Throttled", "Rejected", 0));
        await Assert.That(ConnectedIndexServer.MessageOf(refused)).StartsWith("Sharing limit reached. Nothing was stored. Wait ");
    }

    /// <summary>
    /// The check of the budget takes no permit: with one write left, a dossier is saved on the host, and only the write
    /// after it is refused.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C22")]
    public async Task DossierWrite_WithOneWriteLeft_IsStoredAndTheNextOneIsThrottled(CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(offered: true, cancellationToken);
        using var authorization = new RateLimitedAuthorization(new CapabilityAuthorization(null), Budget(100), Budget(100), sharing: Budget(2));
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken, authorization: authorization);
        await server.CallAsync("index_create",
            new { workspaceId = CatalogSeed.Workspace, shortKey = Key, title = "Wire contracts", storage = Connected }, cancellationToken);

        // Act
        CallToolResult saved = await server.CallAsync("index_dossier_save", Arguments("index_dossier_save"), cancellationToken);
        int after = host.Exchanges.Count;
        CallToolResult refused = await server.CallAsync("index_dossier_upload", Arguments("index_dossier_upload"), cancellationToken);

        // Assert
        await Assert.That(saved.IsError is true).IsFalse().Because(ConnectedIndexServer.MessageOf(saved));
        await Assert.That((ConnectedIndexServer.FailureOf(refused).Kind, host.Exchanges.Count)).IsEqualTo(("Throttled", after));
    }

    private static object Arguments(string tool)
    {
        Guid workspaceId = CatalogSeed.Workspace;
        return tool switch
        {
            "index_dossier_save" => new
            {
                workspaceId,
                shortKey = Key,
                draft = new DossierDraft(s_dossier, s_revision, null, "Dossier", "", "Summary",
                    new DossierPageDraft(new Guid("10000000-0000-0000-0000-000000000054"), "Main", "Main body"), [], [], []),
                storage = Connected
            },
            "index_dossier_upload" => new
            {
                workspaceId,
                shortKey = Key,
                dossierId = s_dossier,
                uploadRevisionId = new Guid("10000000-0000-0000-0000-000000000055"),
                fileName = "Notes.md",
                contentText = "# Notes\n",
                storage = Connected
            },
            _ => throw new InvalidOperationException($"No arguments are known for {tool}.")
        };
    }

    // A budget that grants a number of calls and earns no more during a test.
    private static TokenBucketRateLimiter Budget(int calls) => new(new TokenBucketRateLimiterOptions
    {
        TokenLimit = calls,
        TokensPerPeriod = 1,
        ReplenishmentPeriod = TimeSpan.FromHours(1),
        QueueLimit = 0,
        AutoReplenishment = false
    });

    // A host that keeps its Index data in a database of its own, seeded with one workspace.
    private async Task<ReferenceIndexHost> HostAsync(bool offered, CancellationToken cancellationToken)
    {
        await TestDatabase.CreateAsync(Database, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(Database, cancellationToken: cancellationToken);
        var local = new IndexTestApplication(new IndexTestStore(Database, new SqliteWorkspaceCatalogQueryService(Database)));
        return new(local.Catalogs, local.Documents, ConnectedIndex.Token, local.Dossiers)
        {
            Offered = offered ? IndexContractOperations.All : IndexContractOperations.FirstSlice
        };
    }
}
