using Epic.Database.Migrations;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql;

namespace Epic.ContractTests;

public sealed class WorkspaceCheckoutTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private SqliteWorkspaceCatalogQueryService Sut => new SqliteWorkspaceCatalogQueryService(Path.Combine(_directory.Path, "epic.db"));

    public void Dispose() => _directory.Dispose();

    [Test, Property("Requirement", "workspace-catalog-contracts")]
    public async Task Catalog_PreservesOrganizationScopeEmptyWorkspacesAndCheckoutOrder()
    {
        // Arrange
        var path = Path.Combine(_directory.Path, "epic.db");
        await Epic.Testing.TestDatabase.CreateAsync(path);
        var organization = Guid.NewGuid();
        var emptyId = Guid.NewGuid();
        var populatedId = Guid.NewGuid();
        await using (EpicDbContext db = EpicDbContextFactory.Create(path))
        {
            db.InsertWorkspace(emptyId.ToString("D"), organization.ToString("D"), "a-empty", "Empty");
            db.InsertWorkspace(populatedId.ToString("D"), organization.ToString("D"), "b-members", "Members");
            db.InsertWorkspace(Guid.NewGuid().ToString("D"), Guid.NewGuid().ToString("D"), "outside", "Outside");
            foreach (var name in new[] { "Zulu", "Alpha" })
            {
                var id = Guid.NewGuid().ToString("D");
                db.InsertRepository(id, organization.ToString("D"), populatedId.ToString("D"), "Local");
                db.InsertCheckout(id, populatedId.ToString("D"), organization.ToString("D"), name, name.ToUpperInvariant(), "C:/checkouts/" + name);
            }
        }
        IWorkspaceCatalogQueryService catalog = Sut;

        // Act
        IEnumerable<string> actual = catalog.ListWorkspaces(organization).Select(row => row.Code);

        // Assert
        await Assert.That(actual).IsEquivalentTo(new[] { "a-empty", "b-members" }, CollectionOrdering.Matching);
        await Assert.That(catalog.ListWorkspaces().Count).IsEqualTo(3);
        await Assert.That(catalog.FindWorkspace(emptyId)!.Id).IsEqualTo(emptyId);
        await Assert.That(catalog.FindWorkspace(Guid.NewGuid())).IsNull();
        await Assert.That(catalog.ListRepositories(emptyId)).IsEmpty();
        IReadOnlyList<RepositoryCheckout> repositories = catalog.ListRepositories(populatedId, organization);
        await Assert.That(repositories.Select(row => row.RepositoryName)).IsEquivalentTo(new[] { "Alpha", "Zulu" }, CollectionOrdering.Matching);
        foreach (RepositoryCheckout row in repositories)
        {
            await Assert.That(row.WorkspaceId).IsEqualTo(populatedId);
            await Assert.That(row.CheckoutPath).IsEqualTo("C:/checkouts/" + row.RepositoryName);
        }
        await Assert.That(catalog.ListRepositories(populatedId, Guid.NewGuid())).IsEmpty();
        await Assert.That(catalog.ListRepositories(Guid.NewGuid())).IsEmpty();
        var token = new CancellationToken(true);
        await Assert.That(() => catalog.ListWorkspaces(cancellationToken: token)).Throws<OperationCanceledException>();
        await Assert.That(() => catalog.FindWorkspace(emptyId, token)).Throws<OperationCanceledException>();
        await Assert.That(() => catalog.ListRepositories(populatedId, cancellationToken: token)).Throws<OperationCanceledException>();
        await Assert.That(() => catalog.FindRepository(Guid.NewGuid(), token)).Throws<OperationCanceledException>();
    }
}
