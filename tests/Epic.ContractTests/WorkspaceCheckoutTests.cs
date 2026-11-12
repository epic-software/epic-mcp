using Epic.Infra.Sql;
using Epic.Infra.Sql.Findings;
using Epic.Labs.Workspace.Contracts;
using Xunit;

namespace Epic.ContractTests;

public sealed class WorkspaceCheckoutTests
{
    [Fact, Trait("Requirement", "workspace-catalog-contracts")]
    public async Task Catalog_PreservesOrganizationScopeEmptyWorkspacesAndCheckoutOrder()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        var organization = Guid.NewGuid();
        var emptyId = Guid.NewGuid();
        var populatedId = Guid.NewGuid();
        await using (var db = EpicDbContextFactory.Create(path))
        {
            db.AddRange(new WorkspaceRow(emptyId.ToString("D"), organization.ToString("D"), "a-empty", "Empty"),
                new WorkspaceRow(populatedId.ToString("D"), organization.ToString("D"), "b-members", "Members"),
                new WorkspaceRow(Guid.NewGuid().ToString("D"), Guid.NewGuid().ToString("D"), "outside", "Outside"));
            foreach (var name in new[] { "Zulu", "Alpha" })
            {
                var id = Guid.NewGuid().ToString("D");
                db.Add(new RepositoryRow { RepositoryId = id, OrganizationId = organization.ToString("D"), Origin = "Local" });
                db.Add(new WorkspaceRepositoryRow(id, populatedId.ToString("D"), organization.ToString("D"), name, name.ToUpperInvariant(), "C:/checkouts/" + name));
            }
            await db.SaveChangesAsync();
        }
        IWorkspaceCatalog catalog = new SqlWorkspaceCatalog(path);
        Assert.Equal(new[] { "a-empty", "b-members" }, catalog.ListWorkspaces(organization).Select(row => row.Code));
        Assert.Equal(3, catalog.ListWorkspaces().Count);
        Assert.Equal(emptyId, catalog.FindWorkspace(emptyId)!.Id);
        Assert.Null(catalog.FindWorkspace(Guid.NewGuid()));
        Assert.Empty(catalog.ListRepositories(emptyId));
        var repositories = catalog.ListRepositories(populatedId, organization);
        Assert.Equal(new[] { "Alpha", "Zulu" }, repositories.Select(row => row.RepositoryName));
        Assert.All(repositories, row => { Assert.Equal(populatedId, row.WorkspaceId); Assert.Equal("C:/checkouts/" + row.RepositoryName, row.CheckoutPath); });
        Assert.Empty(catalog.ListRepositories(populatedId, Guid.NewGuid()));
        Assert.Empty(catalog.ListRepositories(Guid.NewGuid()));
        var token = new CancellationToken(true);
        Assert.ThrowsAny<OperationCanceledException>(() => catalog.ListWorkspaces(cancellationToken: token));
        Assert.ThrowsAny<OperationCanceledException>(() => catalog.FindWorkspace(emptyId, token));
        Assert.ThrowsAny<OperationCanceledException>(() => catalog.ListRepositories(populatedId, cancellationToken: token));
        Assert.ThrowsAny<OperationCanceledException>(() => catalog.FindRepository(Guid.NewGuid(), token));
    }
}
