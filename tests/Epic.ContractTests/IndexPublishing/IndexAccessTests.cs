using Epic.Database.Migrations;
using Epic.Index;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;

namespace Epic.ContractTests.IndexPublishing;

/// <summary>
/// Verifies the narrow question that a publish asks before it answers a kept receipt: whether this installation may
/// reach the index.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class IndexAccessTests
{
    private const string Held = "held";

    /// <summary>
    /// The question is answered as the list of the sources is, which an Index tool would otherwise need for it: an index
    /// in a permitted workspace is let through, and one that the workspace does not hold or that is in a workspace
    /// outside the operator's limit is refused with the same words.
    /// </summary>
    /// <param name="permitted">Whether the operator's limit permits the workspace that is asked for.</param>
    /// <param name="shortKey">The key of the index that is asked for.</param>
    /// <param name="refusal">What the caller is told, or null when the index may be reached.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [Arguments(true, Held, null)]
    [Arguments(true, "absent", "Choose an index in this workspace.")]
    [Arguments(false, Held, "Choose a registered Epic workspace.")]
    public async Task RequireIndex_OfAnyIndex_AnswersAsTheListOfItsSourcesDoes(bool permitted, string shortKey, string? refusal,
        CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        string database = Path.Combine(directory.Path, "epic.db");
        await TestDatabase.CreateAsync(database, cancellationToken);
        Guid workspaceId = TransferSamples.Workspace;
        await using (EpicDbContext db = EpicDbContextFactory.Create(database))
        {
            db.InsertWorkspace(workspaceId.ToString("D"), WorkspaceCatalogScope.OrganizationId.ToString("D"), "asked", "Asked");
        }

        var unlimited = new IndexTestStore(database, new SqliteWorkspaceCatalogQueryService(database));
        await new IndexCatalogs(unlimited, unlimited).CreateIndexAsync(workspaceId, Held, "Architecture", "", cancellationToken);
        var limit = WorkspaceAccess.Only(permitted ? workspaceId : Guid.NewGuid());
        var limited = new IndexTestStore(database, new SqliteWorkspaceCatalogQueryService(database, limit));
        var sut = new IndexCatalogs(limited, limited);

        // Act
        string? required = await RefusalAsync(() => sut.RequireIndexAsync(workspaceId, shortKey, cancellationToken));
        string? listed = await RefusalAsync(() => sut.SourcesAsync(workspaceId, shortKey, cancellationToken));

        // Assert
        await Assert.That((required, listed)).IsEqualTo((refusal, refusal));
    }

    private static async Task<string?> RefusalAsync(Func<Task> ask)
    {
        try
        {
            await ask();
            return null;
        }
        catch (IndexNotFoundException refused)
        {
            return refused.Message;
        }
    }
}
