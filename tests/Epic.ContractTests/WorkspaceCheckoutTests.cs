using Epic.Domain.Labs;
using Epic.Infra.Sql;
using Epic.Infra.Sql.Findings;
using Xunit;

namespace Epic.ContractTests;

public sealed class WorkspaceCheckoutTests
{
    [Fact, Trait("Requirement", "labs-workspace-storage")]
    public async Task ListAsync_UsesOrganizationScopeAndPreservesEmptyWorkspacesAndCheckoutOrder()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "epic.db");
        await EpicDatabaseMigrator.ApplyAsync(path);
        var organization = Guid.NewGuid();
        var emptyId = Guid.NewGuid().ToString("D");
        var populatedId = Guid.NewGuid().ToString("D");
        await using (var db = EpicDbContextFactory.Create(path))
        {
            db.AddRange(new WorkspaceRow(emptyId, organization.ToString("D"), "a-empty", "Empty"),
                new WorkspaceRow(populatedId, organization.ToString("D"), "b-members", "Members"),
                new WorkspaceRow(Guid.NewGuid().ToString("D"), Guid.NewGuid().ToString("D"), "outside", "Outside"));
            foreach (var name in new[] { "Zulu", "Alpha" })
            {
                var id = Guid.NewGuid().ToString("D");
                db.Add(new RepositoryRow { RepositoryId = id, OrganizationId = organization.ToString("D"), Origin = "Local" });
                db.Add(new WorkspaceRepositoryRow(id, populatedId, organization.ToString("D"), name, name.ToUpperInvariant(), "C:/checkouts/" + name));
            }
            await db.SaveChangesAsync();
        }
        var rows = await WorkspaceSqlQuery.ListAsync(path, organization);
        Assert.Equal(new[] { "a-empty", "b-members", "b-members" }, rows.Select(x => x.Code));
        Assert.Null(rows[0].RepositoryId);
        Assert.Null(rows[0].Origin);
        Assert.Equal(new[] { "Alpha", "Zulu" }, rows.Skip(1).Select(x => x.CheckoutName));
        Assert.All(rows.Skip(1), row => { Assert.Equal(RepositoryOrigin.Local, row.Origin); Assert.Equal("C:/checkouts/" + row.CheckoutName, row.CheckoutPath); });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => WorkspaceSqlQuery.ListAsync(path, organization, new CancellationToken(true)));
    }
}
