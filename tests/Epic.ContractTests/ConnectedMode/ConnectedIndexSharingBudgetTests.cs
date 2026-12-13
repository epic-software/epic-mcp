using System.Threading.RateLimiting;
using Epic.Index;
using Epic.Mcp.Host;
using Epic.Testing;
using Epic.UnitTests;
using Epic.Workspace.Data.Sql;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Holds the sharing budget of a connected installation to the writes that can reach the host. A write that the
/// connected storage does not offer, a summary request or a dossier, is refused before the sharing action is
/// demanded, so the refusal draws nothing and the next write that the host does offer still goes through.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class ConnectedIndexSharingBudgetTests : IDisposable
{
    private const string Key = "wire";
    private const string NotAvailable =
        "This Index operation is not available for connected indexes yet. Summaries work for local indexes only.";
    private const string NotOffered =
        "This Index operation is not available for connected indexes yet. The host that this installation is connected to does not offer it.";
    private static readonly Guid s_dossier = new("10000000-0000-0000-0000-000000000042");
    private static readonly Guid s_revision = new("10000000-0000-0000-0000-000000000043");
    private readonly TemporaryDirectory _directory = new();

    private string Database => Path.Combine(_directory.Path, "epic.db");

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// With one write to the host left in the sharing budget, a write that the host does not offer is refused with
    /// the message of the connected storage and leaves that one write: the index creation that follows is stored on
    /// the host. A summary is refused without asking the host, and a dossier after the one question what it offers.
    /// </summary>
    /// <param name="tool">The name of a tool that writes and that this host does not offer.</param>
    /// <param name="message">What the caller is told.</param>
    /// <param name="questions">How many requests the refused call sent.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C22")]
    [Arguments("index_document_summary_request", NotAvailable, 0)]
    [Arguments("index_dossier_save", NotOffered, 1)]
    [Arguments("index_dossier_upload", NotOffered, 1)]
    public async Task Write_ThatTheHostDoesNotOffer_IsRefusedWithoutDrawingOnTheSharingBudget(string tool, string message, int questions,
        CancellationToken cancellationToken)
    {
        // Arrange
        ReferenceIndexHost host = await HostAsync(cancellationToken);
        using var authorization = new RateLimitedAuthorization(new CapabilityAuthorization(null), Budget(100), Budget(100), sharing: Budget(1));
        await using ConnectedIndexServer server = await ConnectedIndexServer.StartAsync(host, cancellationToken, authorization: authorization);
        Guid workspaceId = CatalogSeed.Workspace;

        // Act
        CallToolResult refused = await server.CallAsync(tool, Arguments(tool), cancellationToken);
        int askedByTheRefusedCall = host.Exchanges.Count;
        CallToolResult offered = await server.CallAsync("index_create",
            new { workspaceId, shortKey = Key, title = "Wire contracts", storage = "connected" }, cancellationToken);

        // Assert
        (string? kind, _, string? writeOutcome) = ConnectedIndexServer.FailureOf(refused);
        await Assert.That((kind, writeOutcome, ConnectedIndexServer.MessageOf(refused), askedByTheRefusedCall))
            .IsEqualTo(("Validation", "Rejected", message, questions));
        await Assert.That((ConnectedIndexServer.FailureOf(offered).Kind, host.Exchanges.Count)).IsEqualTo((null, questions + 1));
    }

    // The arguments of a write for the host that it does not offer.
    private static object Arguments(string tool)
    {
        Guid workspaceId = CatalogSeed.Workspace;
        const string storage = "connected";
        return tool switch
        {
            "index_document_summary_request" => new { workspaceId, shortKey = Key, documentId = "0123abcd", suggestTitle = true, storage },
            "index_dossier_save" => new
            {
                workspaceId,
                shortKey = Key,
                draft = new DossierDraft(s_dossier, s_revision, null, "Dossier", "", "Summary",
                    new DossierPageDraft(new Guid("10000000-0000-0000-0000-000000000044"), "Main", "Main body"), [], [], []),
                storage
            },
            "index_dossier_upload" => new
            {
                workspaceId,
                shortKey = Key,
                dossierId = s_dossier,
                uploadRevisionId = s_revision,
                fileName = "Notes.md",
                contentText = "# Notes\n",
                storage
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
    private async Task<ReferenceIndexHost> HostAsync(CancellationToken cancellationToken)
    {
        await TestDatabase.CreateAsync(Database, cancellationToken);
        await CatalogSeed.EnsureRepositoryAsync(Database, cancellationToken: cancellationToken);
        var local = new IndexTestApplication(new IndexTestStore(Database, new SqliteWorkspaceCatalogQueryService(Database)));
        return new(local.Catalogs, local.Documents, ConnectedIndex.Token);
    }
}
